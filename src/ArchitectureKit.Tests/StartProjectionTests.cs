using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class StartProjectionTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task TellsWhenItHasCaughtUpAndThenFollowsTheEventsThatAreWritten()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var subject = UniqueNames.Subject("start-projection");
        var stored = await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"));
        var projection = new Collecting();

        var run = Store().StartProjection(Subjects.Exact(subject), projection, cancellationToken: cancellation.Token);
        await run.CaughtUp.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(stored, projection.Applied);
        Assert.Equal(Phase.Live, run.Status.Phase);
        Assert.True(run.Status.HasCaughtUp);

        var written = await WriteAsync(subject, new BookReturned());
        await Eventually.HoldsAsync(() => projection.Applied.Count == 3);

        Assert.Equal(stored.Concat(written), projection.Applied);
        Assert.Equal(written[0], run.Status.Revision);

        await cancellation.CancelAsync();
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(Phase.Stopped, run.Status.Phase);
        Assert.Null(run.Status.Error);
    }

    // Catching up saves the checkpoint once per batch, and live, every event is saved on its own,
    // since a batch would only be saved once the next events arrive, which may take long.
    [Fact]
    public async Task ResumesFromTheCheckpointAndSavesItForEveryEventLive()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var subject = UniqueNames.Subject("start-projection");
        var stored = await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"), new BookReturned());
        var projection = new ResumableCollecting(stored[0]) { BatchSize = 100 };

        var run = Store().StartResumableProjection(Subjects.Exact(subject), projection, cancellationToken: cancellation.Token);
        await run.CaughtUp.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(stored[1..], projection.Applied);
        Assert.Equal([stored[2]], projection.Saved);

        var written = await WriteAsync(subject, new BookBorrowed("john"), new BookReturned());
        await Eventually.HoldsAsync(() => projection.Saved.Count == 3);

        Assert.Equal([stored[2], written[0], written[1]], projection.Saved);

        await cancellation.CancelAsync();
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task CommitsABatchAtATimeWhileCatchingUpAndEveryEventOnItsOwnLive()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var subject = UniqueNames.Subject("start-projection");
        var stored = await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"), new BookReturned());
        var projection = new TransactionalCollecting { BatchSize = 2 };

        var run = Store().StartTransactionalProjection(Subjects.Exact(subject), projection, cancellationToken: cancellation.Token);
        await run.CaughtUp.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal([stored[1], stored[2]], projection.Commits);

        var written = await WriteAsync(subject, new BookBorrowed("john"), new BookReturned());
        await Eventually.HoldsAsync(() => projection.Commits.Count == 4);

        Assert.Equal([stored[1], stored[2], written[0], written[1]], projection.Commits);
        Assert.Equal(stored.Concat(written), projection.Applied);

        await cancellation.CancelAsync();
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task RunsATypedProjection()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var subject = UniqueNames.Subject("start-projection");
        await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"));
        var readers = new ConcurrentQueue<string>();
        var projection = new TypedProjection().On<BookBorrowed>(envelope => readers.Enqueue(envelope.Data.Reader));

        var run = Store().StartProjection(Subjects.Tree(subject), projection, cancellationToken: cancellation.Token);
        await run.CaughtUp.WaitAsync(Patience, TestContext.Current.CancellationToken);
        await WriteAsync($"{subject}/copies/1", new BookBorrowed("john"));
        await Eventually.HoldsAsync(() => readers.Count == 2);

        Assert.Equal(["jane", "john"], readers);

        await cancellation.CancelAsync();
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task HasTheNameItWasGiven()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var subjects = Subjects.Exact(UniqueNames.Subject("start-projection"));

        var named = Store().StartProjection(subjects, new Collecting(), new ProjectionOptions { Name = "catalog" }, cancellation.Token);
        var unnamed = Store().StartProjection(subjects, new Collecting(), cancellationToken: cancellation.Token);

        Assert.Equal("catalog", named.Name);
        Assert.Null(unnamed.Name);

        await cancellation.CancelAsync();
        await Task.WhenAll(named.Completion, unnamed.Completion).WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void RefusesAnEmptyName()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            Store().StartProjection(Subjects.Exact("/books"), new Collecting(), new ProjectionOptions { Name = "" }, TestContext.Current.CancellationToken));

        Assert.Equal("options", exception.ParamName);
        Assert.StartsWith("The option Name needs a name that is not empty.", exception.Message, StringComparison.Ordinal);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNullWhenItIsCalled()
    {
        var store = Store();
        var subjects = Subjects.Exact("/books");
        var cancellationToken = TestContext.Current.CancellationToken;

        Assert.Throws<ArgumentNullException>(() => store.StartProjection(null!, new Collecting(), cancellationToken: cancellationToken));
        Assert.Throws<ArgumentNullException>(() => store.StartProjection(subjects, null!, cancellationToken: cancellationToken));
        Assert.Throws<ArgumentNullException>(() => store.StartResumableProjection(null!, new ResumableCollecting(), cancellationToken: cancellationToken));
        Assert.Throws<ArgumentNullException>(() => store.StartResumableProjection(subjects, null!, cancellationToken: cancellationToken));
        Assert.Throws<ArgumentNullException>(() => store.StartTransactionalProjection(null!, new TransactionalCollecting(), cancellationToken: cancellationToken));
        Assert.Throws<ArgumentNullException>(() => store.StartTransactionalProjection(subjects, null!, cancellationToken: cancellationToken));
    }

    // Starting a projection that is transactional as well like one of another kind would apply its
    // events outside of its transactions.
    [Fact]
    public void RefusesAProjectionThatIsTransactionalAsWell()
    {
        const string Message = "The projection is transactional as well, and starting it like this would apply its events outside of its transactions, so use StartTransactionalProjection instead.";
        var store = Store();
        var subjects = Subjects.Exact("/books");
        var cancellationToken = TestContext.Current.CancellationToken;

        var refusals = new[]
        {
            Assert.Throws<ArgumentException>(() => store.StartProjection(subjects, new TransactionalAsWell.Plain(), cancellationToken: cancellationToken)),
            Assert.Throws<ArgumentException>(() => store.StartProjection(subjects, new TransactionalAsWell.Resumable(), cancellationToken: cancellationToken)),
            Assert.Throws<ArgumentException>(() => store.StartResumableProjection(subjects, new TransactionalAsWell.Resumable(), cancellationToken: cancellationToken)),
        };

        Assert.All(refusals, refusal =>
        {
            Assert.Equal("projection", refusal.ParamName);
            Assert.StartsWith(Message, refusal.Message, StringComparison.Ordinal);
        });
    }

    // A run whose token is canceled before it has caught up has not caught up all the same.
    [Fact]
    public async Task StopsBeforeItHasCaughtUpIfItsTokenIsCanceledAlready()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var run = Store().StartProjection(Subjects.Exact(UniqueNames.Subject("start-projection")), new Collecting(), cancellationToken: cancellation.Token);

        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.CaughtUp);
        Assert.Equal(Phase.Stopped, run.Status.Phase);
        Assert.False(run.Status.HasCaughtUp);
    }

    [Fact]
    public async Task EndsWithAFailureThatTryingAgainWillNotFix()
    {
        var subject = UniqueNames.Subject("start-projection");
        var stored = await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"));
        var failure = new InvalidOperationException("The shelf is on fire.");
        var projection = Projection.From((@event, _) => @event.Id == stored[1] ? throw failure : Task.CompletedTask);

        var run = Store().StartProjection(Subjects.Exact(subject), projection, cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<ProjectionFailedException>(() => run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken));
        Assert.Equal(stored[1], exception.EventId);
        Assert.Same(failure, exception.InnerException);
        Assert.Same(exception, await Assert.ThrowsAsync<ProjectionFailedException>(() => run.CaughtUp));
        Assert.Same(exception, run.Status.Error);
    }

    private Store Store() => new(database.Client, Source);

    private async Task<string[]> WriteAsync(string subject, params IEvent[] events)
    {
        var written = await database.Client.WriteEventsAsync(
            events.Select(@event => new EventCandidate(Source, subject, EventTypes.Of(@event), JsonSerializer.SerializeToElement(@event, @event.GetType(), JsonFormat.Options))),
            token: TestContext.Current.CancellationToken);

        return [.. written.Select(@event => @event.Id)];
    }

    private sealed class Collecting : IProjection
    {
        private readonly ConcurrentQueue<string> _applied = new();

        public IReadOnlyList<string> Applied => [.. _applied];

        public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
        {
            _applied.Enqueue(@event.Id);

            return Task.CompletedTask;
        }
    }

    private sealed class ResumableCollecting(string? checkpoint = null) : IResumableProjection
    {
        private readonly ConcurrentQueue<string> _applied = new();

        private readonly ConcurrentQueue<string> _saved = new();

        private string? _checkpoint = checkpoint;

        public IReadOnlyList<string> Applied => [.. _applied];

        public IReadOnlyList<string> Saved => [.. _saved];

        public int BatchSize { get; init; } = 1;

        public int CatchUpBatchSize => BatchSize;

        public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
        {
            _applied.Enqueue(@event.Id);

            return Task.CompletedTask;
        }

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult(Volatile.Read(ref _checkpoint));

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken)
        {
            _saved.Enqueue(eventId);
            Volatile.Write(ref _checkpoint, eventId);

            return Task.CompletedTask;
        }
    }

    // Applies the events of a batch to a list of its own, and adds them to the applied ones only
    // once the batch is committed, as a database would.
    private sealed class TransactionalCollecting : ITransactionalProjection
    {
        private readonly ConcurrentQueue<string> _applied = new();

        private readonly ConcurrentQueue<string> _commits = new();

        public IReadOnlyList<string> Applied => [.. _applied];

        public IReadOnlyList<string> Commits => [.. _commits];

        public int BatchSize { get; init; } = 1;

        public int CatchUpBatchSize => BatchSize;

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult(_commits.LastOrDefault());

        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken) => Task.FromResult<ITransaction>(new Transaction(this));

        private sealed class Transaction(TransactionalCollecting owner) : ITransaction
        {
            private readonly List<string> _applied = [];

            public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
            {
                _applied.Add(@event.Id);

                return Task.CompletedTask;
            }

            public Task CommitAsync(string lastEventId, CancellationToken cancellationToken)
            {
                foreach (var eventId in _applied)
                {
                    owner._applied.Enqueue(eventId);
                }

                owner._commits.Enqueue(lastEventId);

                return Task.CompletedTask;
            }

            public Task RollbackAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        }
    }

    public sealed record BookAcquired(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.start-projection.book-acquired";
    }

    public sealed record BookBorrowed(string Reader) : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.start-projection.book-borrowed";
    }

    public sealed record BookReturned : IEvent<BookReturned>
    {
        public static string EventType => "io.architecturekit.test.start-projection.book-returned";
    }
}
