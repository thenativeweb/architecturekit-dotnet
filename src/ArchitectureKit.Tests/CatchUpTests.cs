using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class CatchUpTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    [Fact]
    public async Task AppliesWhatIsStoredInOrder()
    {
        var subject = UniqueNames.Subject("catch-up");
        var written = await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"), new BookReturned());
        var projection = new Collecting();

        await Store().CatchUpProjectionAsync(Subjects.Exact(subject), projection, TestContext.Current.CancellationToken);

        Assert.Equal(Ids(written), projection.Applied);
    }

    [Fact]
    public async Task ReadsASubjectTree()
    {
        var subject = UniqueNames.Subject("catch-up");
        var first = await WriteAsync(subject, new BookAcquired("2001"));
        var second = await WriteAsync($"{subject}/copies/1", new BookBorrowed("jane"));
        var projection = new Collecting();

        await Store().CatchUpProjectionAsync(Subjects.Tree(subject), projection, TestContext.Current.CancellationToken);

        Assert.Equal(Ids(first).Concat(Ids(second)), projection.Applied);
    }

    [Fact]
    public async Task LeavesOutTheSubjectsBelowAnExactSubject()
    {
        var subject = UniqueNames.Subject("catch-up");
        var written = await WriteAsync(subject, new BookAcquired("2001"));
        await WriteAsync($"{subject}/copies/1", new BookBorrowed("jane"), new BookReturned());
        var projection = new Collecting();

        await Store().CatchUpProjectionAsync(Subjects.Exact(subject), projection, TestContext.Current.CancellationToken);

        Assert.Equal(Ids(written), projection.Applied);
    }

    // A projection is handed every event as it is stored, whatever its type, so that it can check
    // the event again, or hand it on with a hash that still matches.
    [Fact]
    public async Task HandsEveryEventWithAHashThatStillMatches()
    {
        var subject = UniqueNames.Subject("catch-up");
        await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"), new BookReturned());
        var events = new List<Event>();
        var projection = Projection.From((@event, _) =>
        {
            events.Add(@event);

            return Task.CompletedTask;
        });

        await Store().CatchUpProjectionAsync(Subjects.Exact(subject), projection, TestContext.Current.CancellationToken);

        Assert.Equal(3, events.Count);
        Assert.All(events, @event => @event.VerifyHash());
    }

    [Fact]
    public async Task ResumesFromTheCheckpointOfAResumableProjection()
    {
        var subject = UniqueNames.Subject("catch-up");
        var ids = Ids(await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"), new BookReturned()));
        var projection = new ResumableCollecting { Checkpoint = ids[0] };

        await Store().CatchUpResumableProjectionAsync(Subjects.Exact(subject), projection, TestContext.Current.CancellationToken);

        Assert.Equal(ids[1..], projection.Applied);
        Assert.Equal(ids[1..], projection.Saved);
        Assert.Equal(ids[2], projection.Checkpoint);
    }

    [Fact]
    public async Task SavesNoCheckpointWithNothingToDo()
    {
        var projection = new ResumableCollecting();

        await Store().CatchUpResumableProjectionAsync(Subjects.Exact(UniqueNames.Subject("catch-up")), projection, TestContext.Current.CancellationToken);

        Assert.Empty(projection.Applied);
        Assert.Empty(projection.Saved);
    }

    [Fact]
    public async Task CommitsATransactionWithTheLastEventIdAndResumesFromIt()
    {
        var subject = UniqueNames.Subject("catch-up");
        var ids = Ids(await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"), new BookReturned()));
        var projection = new TransactionalCollecting { BatchSize = 2 };

        await Store().CatchUpTransactionalProjectionAsync(Subjects.Exact(subject), projection, TestContext.Current.CancellationToken);

        Assert.Equal([ids[1], ids[2]], projection.Commits);
        Assert.Equal(ids, projection.Applied);

        var more = Ids(await WriteAsync(subject, new BookBorrowed("john")));
        await Store().CatchUpTransactionalProjectionAsync(Subjects.Exact(subject), projection, TestContext.Current.CancellationToken);

        Assert.Equal(ids.Concat(more), projection.Applied);
        Assert.Equal(more[0], projection.Commits[^1]);
    }

    // The checkpoint is written once per batch while catching up, which is what makes a rebuild
    // fast.
    [Fact]
    public async Task SavesTheCheckpointOncePerBatch()
    {
        var events = FakeDatabase.HashedEvents("/books/42", [.. Enumerable.Range(0, 250).Select(index => (BookBorrowed.EventType, $$"""{"reader":"reader-{{index}}"}"""))]);
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events(events));
        var projection = new ResumableCollecting { BatchSize = 100 };

        await new Store(fakeDatabase.CreateClient(), Source).CatchUpResumableProjectionAsync(Subjects.Exact("/books/42"), projection, TestContext.Current.CancellationToken);

        Assert.Equal(250, projection.Applied.Count);
        Assert.Equal(["99", "199", "249"], projection.Saved);
    }

    // The event of the checkpoint has been applied already, so it is left out of what is read.
    [Fact]
    public async Task ReadsAfterTheCheckpoint()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events([]));

        await new Store(fakeDatabase.CreateClient(), Source).CatchUpResumableProjectionAsync(Subjects.Tree("/books"), new ResumableCollecting { Checkpoint = "7" }, TestContext.Current.CancellationToken);

        var request = Assert.Single(fakeDatabase.Requests);
        using var body = JsonDocument.Parse(request.Body ?? "{}");
        var options = body.RootElement.GetProperty("options");
        Assert.Equal("/books", body.RootElement.GetProperty("subject").GetString());
        Assert.True(options.GetProperty("recursive").GetBoolean());
        Assert.Equal("7", options.GetProperty("lowerBound").GetProperty("id").GetString());
        Assert.Equal("exclusive", options.GetProperty("lowerBound").GetProperty("type").GetString());
    }

    // A checkpoint comes from the storage of the projection rather than from a caller, so one that
    // is not a revision is a permanent failure, which is answered with 500, as a broken ID that a
    // view or an envelope holds is, while the NotARevisionException within it tells what is wrong.
    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    public async Task RefusesACheckpointThatIsNotARevision(string checkpoint)
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events([]));
        var store = new Store(fakeDatabase.CreateClient(), Source);

        var ofResumable = await Assert.ThrowsAsync<PermanentException>(() =>
            store.CatchUpResumableProjectionAsync(Subjects.Exact("/books"), new ResumableCollecting { Checkpoint = checkpoint }, TestContext.Current.CancellationToken));
        var ofTransactional = await Assert.ThrowsAsync<PermanentException>(() =>
            store.CatchUpTransactionalProjectionAsync(Subjects.Exact("/books"), new TransactionalCollecting { Commits = { checkpoint } }, TestContext.Current.CancellationToken));

        foreach (var exception in new[] { ofResumable, ofTransactional })
        {
            Assert.Equal($"The checkpoint '{checkpoint}' that the projection returned is not a revision.", exception.Message);
            Assert.Equal(checkpoint, Assert.IsType<NotARevisionException>(exception.InnerException).Revision);
            Assert.Equal(500, HttpApi.StatusFor(exception));
        }

        Assert.Empty(fakeDatabase.Requests);
    }

    // A failure of the projection keeps its category, which tells whether trying again may help.
    [Fact]
    public async Task ReportsAFailingApplyWithTheEventAndTheFailure()
    {
        var subject = UniqueNames.Subject("catch-up");
        var ids = Ids(await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane")));
        var failure = new TransientException("The shelf is locked.");
        var projection = Projection.From((@event, _) => @event.Id == ids[1] ? throw failure : Task.CompletedTask);

        var exception = await Assert.ThrowsAsync<ProjectionFailedException>(() =>
            Store().CatchUpProjectionAsync(Subjects.Exact(subject), projection, TestContext.Current.CancellationToken));

        Assert.Equal(ids[1], exception.EventId);
        Assert.Same(failure, exception.InnerException);
    }

    // A typed projection hands on what a handler throws unchanged, so catching up with it names the
    // event, as for any other projection, and keeps the failure as it is.
    [Theory]
    [MemberData(nameof(ApplyFailures.Names), MemberType = typeof(ApplyFailures))]
    public async Task ReportsAFailingHandlerOfATypedProjectionWithTheEventAndTheFailure(string failureName)
    {
        var subject = UniqueNames.Subject("catch-up");
        var ids = Ids(await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane")));
        var failure = ApplyFailures.Of(failureName);
        var projection = new TypedProjection().On<BookBorrowed>(_ => throw failure);

        var exception = await Assert.ThrowsAsync<ProjectionFailedException>(() =>
            Store().CatchUpProjectionAsync(Subjects.Exact(subject), projection, TestContext.Current.CancellationToken));

        Assert.Equal(ids[1], exception.EventId);
        Assert.Same(failure, exception.InnerException);
    }

    [Fact]
    public async Task StopsWhenTheCheckpointCannotBeRead()
    {
        var failure = new InvalidOperationException("The checkpoint cannot be read.");
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events([]));
        var projection = new ResumableCollecting { CheckpointFailure = failure };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new Store(fakeDatabase.CreateClient(), Source).CatchUpResumableProjectionAsync(Subjects.Exact("/books"), projection, TestContext.Current.CancellationToken));

        Assert.Same(failure, exception);
        Assert.Empty(fakeDatabase.Requests);
    }

    public static TheoryData<string, string> ThrowingMembers => new()
    {
        { "resumable", "GetCheckpointAsync" },
        { "resumable", "CatchUpBatchSize" },
        { "resumable", "ApplyAsync" },
        { "resumable", "SaveCheckpointAsync" },
        { "transactional", "GetCheckpointAsync" },
        { "transactional", "CatchUpBatchSize" },
        { "transactional", "BeginAsync" },
        { "transactional", "ApplyAsync" },
        { "transactional", "CommitAsync" },
    };

    // .NET tells no bug from a failure, so whatever a projection throws comes back from catching
    // up, named with the event where it was applying one, and unchanged anywhere else.
    [Theory]
    [MemberData(nameof(ThrowingMembers))]
    public async Task ComesBackWithWhateverTheProjectionThrows(string kind, string member)
    {
        var failure = new InvalidOperationException("The shelf is on fire.");
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events(FakeDatabase.HashedEvents("/books/42", (BookAcquired.EventType, """{"title":"2001"}"""))));
        var store = new Store(fakeDatabase.CreateClient(), Source);

        var exception = await Record.ExceptionAsync(() => kind == "resumable"
            ? store.CatchUpResumableProjectionAsync(Subjects.Exact("/books/42"), new ResumableCollecting { ThrowIn = member, Failure = failure }, TestContext.Current.CancellationToken)
            : store.CatchUpTransactionalProjectionAsync(Subjects.Exact("/books/42"), new TransactionalCollecting { ThrowIn = member, Failure = failure }, TestContext.Current.CancellationToken));

        if (member == "ApplyAsync")
        {
            var failed = Assert.IsType<ProjectionFailedException>(exception);
            Assert.Equal("0", failed.EventId);
            Assert.Same(failure, failed.InnerException);
        }
        else
        {
            Assert.Same(failure, exception);
        }
    }

    public static TheoryData<string, string, int> StepsOutsideOfApplying => new()
    {
        { "resumable", "GetCheckpointAsync", 1 },
        { "resumable", "SaveCheckpointAsync", 1 },
        { "resumable", "SaveCheckpointAsync", 2 },
        { "transactional", "GetCheckpointAsync", 1 },
        { "transactional", "BeginAsync", 1 },
        { "transactional", "CommitAsync", 1 },
        { "transactional", "CommitAsync", 2 },
    };

    // A projection that is stopped while it reads or saves its checkpoint, or begins or commits a
    // transaction, may report the cancellation in words of its own, as a database does, which is a
    // cancellation all the same once the caller has canceled, as it is while the projection applies
    // an event. The failure comes as the inner exception, so that it is not lost. With a batch size
    // of 2, the one event does not fill its batch, which is then committed after reading rather
    // than once it is full, so that both places that commit are covered.
    [Theory]
    [MemberData(nameof(StepsOutsideOfApplying))]
    public async Task TakesAFailureOutsideOfApplyingAfterCancelingForACancellation(string kind, string member, int batchSize)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var failure = new InvalidOperationException("The statement was canceled on request of the user.");
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events(FakeDatabase.HashedEvents("/books/42", (BookAcquired.EventType, """{"title":"2001"}"""))));
        var store = new Store(fakeDatabase.CreateClient(), Source);

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => kind == "resumable"
            ? store.CatchUpResumableProjectionAsync(Subjects.Exact("/books/42"), new ResumableCollecting { ThrowIn = member, Failure = failure, Canceling = cancellation, BatchSize = batchSize }, cancellation.Token)
            : store.CatchUpTransactionalProjectionAsync(Subjects.Exact("/books/42"), new TransactionalCollecting { ThrowIn = member, Failure = failure, Canceling = cancellation, BatchSize = batchSize }, cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal("Reading the subject '/books/42' was canceled.", exception.Message);
        Assert.Same(failure, exception.InnerException);
    }

    [Fact]
    public async Task RefusesAnEventWhoseHashDoesNotMatch()
    {
        var events = FakeDatabase.HashedEvents("/books/42", (BookAcquired.EventType, """{"title":"2001"}"""), (BookBorrowed.EventType, """{"reader":"jane"}"""));
        var tampered = events[1].Replace("\"reader\":\"jane\"", "\"reader\":\"john\"", StringComparison.Ordinal);
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events([events[0], tampered]));
        var projection = new Collecting();

        var exception = await Assert.ThrowsAsync<UnverifiedException>(() =>
            new Store(fakeDatabase.CreateClient(), Source).CatchUpProjectionAsync(Subjects.Exact("/books/42"), projection, TestContext.Current.CancellationToken));

        Assert.Equal("The event '1' on the subject '/books/42' could not be verified.", exception.Message);
        Assert.Equal(["0"], projection.Applied);
    }

    [Fact]
    public async Task SortsTheFailuresOfReadingAsReadingDoes()
    {
        var unreachable = new Store(new UnreachableDatabase().CreateClient(), Source);
        var rejecting = new Store(new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.Unauthorized, "Unauthorized")).CreateClient(), Source);

        var transient = await Assert.ThrowsAsync<TransientException>(() =>
            unreachable.CatchUpProjectionAsync(Subjects.Exact("/books"), new Collecting(), TestContext.Current.CancellationToken));
        var permanent = await Assert.ThrowsAsync<PermanentException>(() =>
            rejecting.CatchUpProjectionAsync(Subjects.Tree("/books"), new Collecting(), TestContext.Current.CancellationToken));

        Assert.Equal("Reading the subject '/books' failed.", transient.Message);
        Assert.Equal("Reading the subject '/books' and the subjects below it failed, since the database rejected the API token.", permanent.Message);
    }

    // A read model that is only partly built must not look complete.
    [Fact]
    public async Task FailsWhenItIsCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var projection = new TransactionalCollecting();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Store().CatchUpTransactionalProjectionAsync(Subjects.Exact(UniqueNames.Subject("catch-up")), projection, cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Empty(projection.Commits);
    }

    [Fact]
    public async Task RunsAProjectionThatIsAStruct()
    {
        var subject = UniqueNames.Subject("catch-up");
        var written = await WriteAsync(subject, new BookAcquired("2001"));
        var applied = new List<string>();

        await Store().CatchUpProjectionAsync(Subjects.Exact(subject), new CollectingStruct(applied), TestContext.Current.CancellationToken);

        Assert.Equal(Ids(written), applied);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNullWhenItIsCalled()
    {
        var store = Store();
        var subjects = Subjects.Exact("/books");
        var cancellationToken = TestContext.Current.CancellationToken;

        Assert.Throws<ArgumentNullException>(() => { _ = store.CatchUpProjectionAsync(null!, new Collecting(), cancellationToken); });
        Assert.Throws<ArgumentNullException>(() => { _ = store.CatchUpProjectionAsync(subjects, null!, cancellationToken); });
        Assert.Throws<ArgumentNullException>(() => { _ = store.CatchUpResumableProjectionAsync(null!, new ResumableCollecting(), cancellationToken); });
        Assert.Throws<ArgumentNullException>(() => { _ = store.CatchUpResumableProjectionAsync(subjects, null!, cancellationToken); });
        Assert.Throws<ArgumentNullException>(() => { _ = store.CatchUpTransactionalProjectionAsync(null!, new TransactionalCollecting(), cancellationToken); });
        Assert.Throws<ArgumentNullException>(() => { _ = store.CatchUpTransactionalProjectionAsync(subjects, null!, cancellationToken); });
    }

    // Catching up with a projection that is transactional as well like with one of another kind
    // would apply its events outside of its transactions.
    [Fact]
    public void RefusesAProjectionThatIsTransactionalAsWell()
    {
        const string Message = "The projection is transactional as well, and catching up with it like this would apply its events outside of its transactions, so use CatchUpTransactionalProjectionAsync instead.";
        var store = Store();
        var subjects = Subjects.Exact("/books");
        var cancellationToken = TestContext.Current.CancellationToken;

        var refusals = new[]
        {
            Assert.Throws<ArgumentException>(() => { _ = store.CatchUpProjectionAsync(subjects, new TransactionalAsWell.Plain(), cancellationToken); }),
            Assert.Throws<ArgumentException>(() => { _ = store.CatchUpProjectionAsync(subjects, new TransactionalAsWell.Resumable(), cancellationToken); }),
            Assert.Throws<ArgumentException>(() => { _ = store.CatchUpResumableProjectionAsync(subjects, new TransactionalAsWell.Resumable(), cancellationToken); }),
        };

        Assert.All(refusals, refusal =>
        {
            Assert.Equal("projection", refusal.ParamName);
            Assert.StartsWith(Message, refusal.Message, StringComparison.Ordinal);
        });
    }

    private Store Store() => new(database.Client, Source);

    private static string[] Ids(IEnumerable<Event> events) => [.. events.Select(@event => @event.Id)];

    private async Task<IReadOnlyList<Event>> WriteAsync(string subject, params IEvent[] events) =>
        await database.Client.WriteEventsAsync(
            events.Select(@event => new EventCandidate(Source, subject, EventTypes.Of(@event), JsonSerializer.SerializeToElement(@event, @event.GetType(), JsonFormat.Options))),
            token: TestContext.Current.CancellationToken);

    private class Collecting : IProjection
    {
        public List<string> Applied { get; } = [];

        public string? ThrowIn { get; init; }

        public Exception? Failure { get; init; }

        // Canceled just before the failure is thrown, as when the projection is stopped while it
        // is in the member it throws in.
        public CancellationTokenSource? Canceling { get; init; }

        public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
        {
            ThrowIfIn(nameof(ApplyAsync));
            Applied.Add(@event.Id);

            return Task.CompletedTask;
        }

        protected void ThrowIfIn(string member)
        {
            if (ThrowIn == member && Failure is not null)
            {
                Canceling?.Cancel();

                throw Failure;
            }
        }
    }

    private sealed class ResumableCollecting : Collecting, IResumableProjection
    {
        public string? Checkpoint { get; set; }

        public Exception? CheckpointFailure { get; init; }

        public int BatchSize { get; init; } = 1;

        public List<string> Saved { get; } = [];

        int IResumableProjection.CatchUpBatchSize
        {
            get
            {
                ThrowIfIn(nameof(IResumableProjection.CatchUpBatchSize));

                return BatchSize;
            }
        }

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken)
        {
            if (CheckpointFailure is not null)
            {
                throw CheckpointFailure;
            }

            ThrowIfIn(nameof(GetCheckpointAsync));

            return Task.FromResult(Checkpoint);
        }

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken)
        {
            ThrowIfIn(nameof(SaveCheckpointAsync));
            Saved.Add(eventId);
            Checkpoint = eventId;

            return Task.CompletedTask;
        }
    }

    // Applies the events of a batch to a list of its own, and adds them to the applied ones only
    // once the batch is committed, as a database would.
    private sealed class TransactionalCollecting : ITransactionalProjection
    {
        public List<string> Applied { get; } = [];

        public List<string> Commits { get; } = [];

        public int BatchSize { get; init; } = 1;

        public string? ThrowIn { get; init; }

        public Exception? Failure { get; init; }

        // Canceled just before the failure is thrown, as when the projection is stopped while it
        // is in the member it throws in.
        public CancellationTokenSource? Canceling { get; init; }

        int ITransactionalProjection.CatchUpBatchSize
        {
            get
            {
                ThrowIfIn(nameof(ITransactionalProjection.CatchUpBatchSize));

                return BatchSize;
            }
        }

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken)
        {
            ThrowIfIn(nameof(GetCheckpointAsync));

            return Task.FromResult(Commits.Count == 0 ? null : Commits[^1]);
        }

        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken)
        {
            ThrowIfIn(nameof(BeginAsync));

            return Task.FromResult<ITransaction>(new Transaction(this));
        }

        public void ThrowIfIn(string member)
        {
            if (ThrowIn == member && Failure is not null)
            {
                Canceling?.Cancel();

                throw Failure;
            }
        }

        private sealed class Transaction(TransactionalCollecting owner) : ITransaction
        {
            private readonly List<string> _applied = [];

            public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
            {
                owner.ThrowIfIn(nameof(ApplyAsync));
                _applied.Add(@event.Id);

                return Task.CompletedTask;
            }

            public Task CommitAsync(string lastEventId, CancellationToken cancellationToken)
            {
                owner.ThrowIfIn(nameof(CommitAsync));
                owner.Applied.AddRange(_applied);
                owner.Commits.Add(lastEventId);

                return Task.CompletedTask;
            }

            public Task RollbackAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        }
    }

    private readonly struct CollectingStruct(List<string> applied) : IProjection
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
        {
            applied.Add(@event.Id);

            return Task.CompletedTask;
        }
    }

    public sealed record BookAcquired(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.catch-up.book-acquired";
    }

    public sealed record BookBorrowed(string Reader) : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.catch-up.book-borrowed";
    }

    public sealed record BookReturned : IEvent<BookReturned>
    {
        public static string EventType => "io.architecturekit.test.catch-up.book-returned";
    }
}
