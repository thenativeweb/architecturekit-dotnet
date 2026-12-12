using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.Testing;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

// These tests reach into the kit, as the Go tests of drive do, since the batching of the drive is
// the part that is hard to hit from the outside and easy to get wrong.
public class ProjectingTests
{
    private const string Doing = "reading the subject '/books'";

    private static readonly Action<Event> _unverified = _ => { };

    [Fact]
    public async Task KeepsNoCheckpointForAProjectionThatIsRebuilt()
    {
        var target = new Recorder();

        var lastEventId = await DriveAsync(new RebuildWriter(target), Events("0", "1", "2"), batchSize: 1);

        Assert.Equal("2", lastEventId);
        Assert.Equal(["apply 0", "apply 1", "apply 2"], target.Log);
    }

    [Fact]
    public async Task SavesTheCheckpointOfAResumableProjectionAfterEveryEvent()
    {
        var target = new ResumableRecorder();

        await DriveAsync(new ResumableWriter(target), Events("0", "1"), batchSize: 1);

        Assert.Equal(["apply 0", "checkpoint 0", "apply 1", "checkpoint 1"], target.Log);
    }

    [Fact]
    public async Task HonorsTheBatchSize()
    {
        var target = new ResumableRecorder();

        await DriveAsync(new ResumableWriter(target), Events("0", "1", "2", "3"), batchSize: 2);

        Assert.Equal(["apply 0", "apply 1", "checkpoint 1", "apply 2", "apply 3", "checkpoint 3"], target.Log);
    }

    [Fact]
    public async Task CommitsAnIncompleteFinalBatch()
    {
        var target = new ResumableRecorder();

        await DriveAsync(new ResumableWriter(target), Events("0", "1", "2"), batchSize: 2);

        Assert.Equal(["apply 0", "apply 1", "checkpoint 1", "apply 2", "checkpoint 2"], target.Log);
    }

    [Fact]
    public async Task BracketsEachBatchInATransactionAndDisposesOfIt()
    {
        var target = new TransactionalRecorder();

        await DriveAsync(new TransactionalWriter(target), Events("0", "1", "2"), batchSize: 2);

        Assert.Equal(["begin", "apply 0", "apply 1", "commit 1", "dispose", "begin", "apply 2", "commit 2", "dispose"], target.Log);
    }

    [Fact]
    public async Task RollsBackWhenApplyFails()
    {
        var target = new TransactionalRecorder { FailOn = "1" };

        var exception = await Assert.ThrowsAsync<ProjectionFailedException>(() => DriveAsync(new TransactionalWriter(target), Events("0", "1", "2"), batchSize: 10));

        Assert.Equal(["begin", "apply 0", "rollback", "dispose"], target.Log);
        Assert.Equal("1", exception.EventId);
        Assert.Null(exception.RollbackFailure);
        Assert.Equal("Applying the event '1' failed.", exception.Message);
        Assert.Equal("Refusing 1.", Assert.IsType<PermanentException>(exception.InnerException).Message);
    }

    // The event that failed is never applied, and neither is anything after it.
    [Fact]
    public async Task RollsBackWhenAnEventFailsVerification()
    {
        var target = new TransactionalRecorder();
        var refusal = new UnverifiedException("The event '1' on the subject '/books/42' could not be verified.");

        var exception = await Assert.ThrowsAsync<UnverifiedException>(() =>
            Projecting.DriveAsync(new TransactionalWriter(target), Events("0", "1", "2"), @event => { if (@event.Id == "1") { throw refusal; } }, 10, Doing, run: null, TestContext.Current.CancellationToken));

        Assert.Same(refusal, exception);
        Assert.Equal(["begin", "apply 0", "rollback", "dispose"], target.Log);
    }

    // A stream that breaks off is transient, since reading again may succeed.
    [Fact]
    public async Task RollsBackWhenTheStreamFails()
    {
        var target = new TransactionalRecorder();
        var broken = new InvalidOperationException("The connection was lost.");

        var exception = await Assert.ThrowsAsync<TransientException>(() => DriveAsync(new TransactionalWriter(target), FailingEvents(2, broken), batchSize: 10));

        Assert.Equal(["begin", "apply 0", "apply 1", "rollback", "dispose"], target.Log);
        Assert.Equal("Reading the subject '/books' failed.", exception.Message);
        Assert.Same(broken, exception.InnerException);
    }

    [Fact]
    public async Task ReportsAFailingBeginUnchangedWithoutApplying()
    {
        var failure = new InvalidOperationException("There is no connection.");
        var target = new TransactionalRecorder { BeginFailure = failure };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => DriveAsync(new TransactionalWriter(target), Events("0"), batchSize: 1));

        Assert.Same(failure, exception);
        Assert.Empty(target.Log);
    }

    [Fact]
    public async Task FailsWhenItIsCanceledBeforeItBegins()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Projecting.DriveAsync(new RebuildWriter(new Recorder()), Events("0"), _unverified, 1, Doing, run: null, cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal("Reading the subject '/books' was canceled.", exception.Message);
    }

    // A batch that a cancellation cuts short is rolled back, so that the data does not run ahead of
    // the checkpoint.
    [Fact]
    public async Task RollsBackWhenItIsCanceledHalfway()
    {
        using var cancellation = new CancellationTokenSource();
        var target = new TransactionalRecorder { OnApply = _ => cancellation.Cancel() };

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Projecting.DriveAsync(new TransactionalWriter(target), Events("0", "1"), _unverified, 10, Doing, run: null, cancellation.Token));

        Assert.Equal(["begin", "apply 0", "rollback", "dispose"], target.Log);
        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    // A projection that is stopped while it applies an event may throw because of it, which is a
    // cancellation, not a failure of the projection.
    [Fact]
    public async Task TakesACancellationWithinApplyForACancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var target = new TransactionalRecorder
        {
            OnApply = token =>
            {
                cancellation.Cancel();
                token.ThrowIfCancellationRequested();
            },
        };

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Projecting.DriveAsync(new TransactionalWriter(target), Events("0"), _unverified, 10, Doing, run: null, cancellation.Token));

        Assert.Equal(["begin", "rollback", "dispose"], target.Log);
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal("Reading the subject '/books' was canceled.", exception.Message);

        var failure = Assert.IsType<ProjectionFailedException>(exception.InnerException);
        Assert.Equal("0", failure.EventId);
        Assert.IsType<OperationCanceledException>(failure.InnerException);
    }

    // A projection may report the cancellation wrapped in an exception of its own, or in words of
    // its own, as a database does, which is a cancellation all the same once the caller has
    // canceled. The failure still names the event.
    [Theory]
    [InlineData("wrapped")]
    [InlineData("in words of its own")]
    public async Task TakesAnyFailureWithinApplyAfterCancelingForACancellation(string reported)
    {
        using var cancellation = new CancellationTokenSource();
        var thrown = reported == "wrapped"
            ? new InvalidOperationException("Applying the event failed.", new OperationCanceledException(cancellation.Token))
            : new InvalidOperationException("The statement was canceled on request of the user.");
        var target = new TransactionalRecorder
        {
            OnApply = _ =>
            {
                cancellation.Cancel();

                throw thrown;
            },
        };

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Projecting.DriveAsync(new TransactionalWriter(target), Events("0"), _unverified, 10, Doing, run: null, cancellation.Token));

        Assert.Equal(["begin", "rollback", "dispose"], target.Log);
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal("Reading the subject '/books' was canceled.", exception.Message);

        var failure = Assert.IsType<ProjectionFailedException>(exception.InnerException);
        Assert.Equal("0", failure.EventId);
        Assert.Null(failure.RollbackFailure);
        Assert.Same(thrown, failure.InnerException);
    }

    // A failure of the rollback is never taken for a cancellation, so that it is not hidden.
    [Fact]
    public async Task ReportsAFailingRollbackAfterCancelingAsAFailure()
    {
        using var cancellation = new CancellationTokenSource();
        var rollbackFailure = new InvalidOperationException("Rolling back did not work either.");
        var target = new TransactionalRecorder
        {
            OnApply = token =>
            {
                cancellation.Cancel();
                token.ThrowIfCancellationRequested();
            },
            RollbackFailure = rollbackFailure,
        };

        var exception = await Assert.ThrowsAsync<ProjectionFailedException>(() =>
            Projecting.DriveAsync(new TransactionalWriter(target), Events("0"), _unverified, 10, Doing, run: null, cancellation.Token));

        Assert.Equal("0", exception.EventId);
        Assert.Same(rollbackFailure, exception.RollbackFailure);
        Assert.IsType<OperationCanceledException>(exception.InnerException);
    }

    [Fact]
    public async Task HandsTheTokenToTheProjectionAndRollsBackWithOneThatIsNeverCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        var target = new TransactionalRecorder { FailOn = "0" };

        await Assert.ThrowsAsync<ProjectionFailedException>(() =>
            Projecting.DriveAsync(new TransactionalWriter(target), Events("0"), _unverified, 1, Doing, run: null, cancellation.Token));

        Assert.Equal(cancellation.Token, target.BeginToken);
        Assert.Equal(cancellation.Token, target.ApplyToken);
        Assert.False(target.RollbackToken.CanBeCanceled);
    }

    [Fact]
    public async Task StopsWhenSavingTheCheckpointFails()
    {
        var failure = new InvalidOperationException("The storage of the checkpoint is full.");
        var target = new ResumableRecorder { SaveFailure = failure };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => DriveAsync(new ResumableWriter(target), Events("0", "1"), batchSize: 1));

        Assert.Same(failure, exception);
        Assert.Equal(["apply 0"], target.Log);
    }

    // The batch is larger than the stream, so the only commit is the one after the last event.
    [Fact]
    public async Task StopsWhenTheFinalCommitFails()
    {
        var failure = new InvalidOperationException("The storage of the checkpoint is full.");
        var target = new ResumableRecorder { SaveFailure = failure };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => DriveAsync(new ResumableWriter(target), Events("0", "1"), batchSize: 10));

        Assert.Same(failure, exception);
        Assert.Equal(["apply 0", "apply 1"], target.Log);
    }

    // The event that failed has to be tried again, so catching up again goes on after the last
    // event that was applied, rather than after the one that failed.
    [Fact]
    public async Task DoesNotCountAnEventThatAResumableProjectionFailedToApply()
    {
        var writer = new ResumableWriter(new ResumableRecorder { Start = "7", FailOn = "1" });

        await Assert.ThrowsAsync<ProjectionFailedException>(() => DriveAsync(writer, Events("0", "1", "2"), batchSize: 10));

        Assert.Equal("0", await writer.GetCheckpointAsync(TestContext.Current.CancellationToken));
    }

    // A commit that fails has to roll back itself, so the drive does not roll back after it, but
    // disposes of the transaction all the same.
    [Fact]
    public async Task DoesNotRollBackWhenACommitFails()
    {
        var failure = new InvalidOperationException("The transaction cannot be committed.");
        var target = new TransactionalRecorder { CommitFailure = failure };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => DriveAsync(new TransactionalWriter(target), Events("0"), batchSize: 1));

        Assert.Same(failure, exception);
        Assert.Equal(["begin", "apply 0", "dispose"], target.Log);
    }

    // The batch is larger than the stream, so the only commit is the one after the last event,
    // which has to roll back itself as well.
    [Fact]
    public async Task DoesNotRollBackWhenTheFinalCommitFails()
    {
        var failure = new InvalidOperationException("The transaction cannot be committed.");
        var target = new TransactionalRecorder { CommitFailure = failure };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => DriveAsync(new TransactionalWriter(target), Events("0", "1"), batchSize: 10));

        Assert.Same(failure, exception);
        Assert.Equal(["begin", "apply 0", "apply 1", "dispose"], target.Log);
    }

    // The failure that caused the rollback has to survive, and the failure of the rollback comes
    // with it rather than replacing it.
    [Fact]
    public async Task ReportsAFailingRollbackAlongsideTheCause()
    {
        var rollbackFailure = new InvalidOperationException("Rolling back did not work either.");
        var target = new TransactionalRecorder { FailOn = "1", RollbackFailure = rollbackFailure };

        var exception = await Assert.ThrowsAsync<ProjectionFailedException>(() => DriveAsync(new TransactionalWriter(target), Events("0", "1"), batchSize: 10));

        Assert.Equal("1", exception.EventId);
        Assert.Same(rollbackFailure, exception.RollbackFailure);
        Assert.IsType<PermanentException>(exception.InnerException);
        Assert.Equal("Applying the event '1' failed, and rolling back failed as well.", exception.Message);
        Assert.Equal(["begin", "apply 0", "rollback", "dispose"], target.Log);
    }

    // The rollback concerns the batch, not an event, so the failure names none.
    [Fact]
    public async Task ReportsAFailingRollbackAfterABrokenStream()
    {
        var rollbackFailure = new InvalidOperationException("Rolling back did not work either.");
        var target = new TransactionalRecorder { RollbackFailure = rollbackFailure };

        var exception = await Assert.ThrowsAsync<ProjectionFailedException>(() =>
            DriveAsync(new TransactionalWriter(target), FailingEvents(1, new InvalidOperationException("The connection was lost.")), batchSize: 10));

        Assert.Null(exception.EventId);
        Assert.Same(rollbackFailure, exception.RollbackFailure);
        Assert.IsType<TransientException>(exception.InnerException);
        Assert.Equal("The projection failed, and rolling back failed as well.", exception.Message);
    }

    public static TheoryData<string> Kinds => ["rebuild", "resumable", "transactional"];

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task NamesTheEventAProjectionRefused(string kind)
    {
        var (writer, log) = WriterOfKind(kind, failOn: "1");

        var exception = await Assert.ThrowsAsync<ProjectionFailedException>(() => DriveAsync(writer, Events("0", "1", "2"), batchSize: 10));

        Assert.Equal("1", exception.EventId);
        Assert.Equal("Applying the event '1' failed.", exception.Message);
        Assert.Equal("Refusing 1.", Assert.IsType<PermanentException>(exception.InnerException).Message);
        Assert.Contains("apply 0", log());
        Assert.DoesNotContain("apply 2", log());
    }

    // .NET tells no bug from a failure, so an exception that no projection would throw on purpose
    // is a failure like any other, and named as such.
    [Fact]
    public async Task NamesTheEventOfAnUnexpectedException()
    {
        var projection = Projection.From((@event, _) => @event.Id == "1" ? throw new NullReferenceException() : Task.CompletedTask);

        var exception = await Assert.ThrowsAsync<ProjectionFailedException>(() => DriveAsync(new RebuildWriter(projection), Events("0", "1"), batchSize: 1));

        Assert.Equal("1", exception.EventId);
        Assert.IsType<NullReferenceException>(exception.InnerException);
    }

    // A projection may throw before it returns its task, or fail the task it returns, which is the
    // same to the drive.
    [Fact]
    public async Task TakesAnExceptionThrownBeforeTheTaskForAFailedTask()
    {
        var failure = new InvalidOperationException("The shelf is full.");
        var throwing = Projection.From((_, _) => throw failure);
        var failing = Projection.From((_, _) => Task.FromException(failure));

        var thrown = await Assert.ThrowsAsync<ProjectionFailedException>(() => DriveAsync(new RebuildWriter(throwing), Events("0"), batchSize: 1));
        var failed = await Assert.ThrowsAsync<ProjectionFailedException>(() => DriveAsync(new RebuildWriter(failing), Events("0"), batchSize: 1));

        Assert.Same(failure, thrown.InnerException);
        Assert.Same(failure, failed.InnerException);
    }

    [Fact]
    public void ExcludesTheCheckpointFromTheEventsRead()
    {
        var bound = Projecting.BoundAfter("7");

        Assert.Null(Projecting.BoundAfter(null));
        Assert.NotNull(bound);
        Assert.Equal("7", bound.Id);
        Assert.Equal(BoundType.Exclusive, bound.Type);
    }

    // A projection that announces nonsense is corrected rather than trusted.
    [Fact]
    public void DefaultsTheBatchSizeToOneAndClampsIt()
    {
        Assert.Equal(1, Projecting.BatchSizeOf(1));
        Assert.Equal(1, Projecting.BatchSizeOf(0));
        Assert.Equal(1, Projecting.BatchSizeOf(-5));
        Assert.Equal(500, Projecting.BatchSizeOf(500));
    }

    [Fact]
    public async Task HasWritersWithoutTransactionsThatAreHarmless()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var rebuild = new RebuildWriter(new Recorder());
        var resumable = new ResumableWriter(new ResumableRecorder { Start = "7" });
        var transactional = new TransactionalWriter(new TransactionalRecorder { Start = "9" });

        Assert.Null(await rebuild.GetCheckpointAsync(cancellationToken));
        Assert.Equal("7", await resumable.GetCheckpointAsync(cancellationToken));
        Assert.Equal("9", await transactional.GetCheckpointAsync(cancellationToken));

        // Nothing was begun, so nothing can fail, and rolling back without an open transaction does
        // nothing.
        await rebuild.RollbackAsync();
        await resumable.RollbackAsync();
        await transactional.RollbackAsync();
    }

    private static Task<string?> DriveAsync(IProjectionWriter writer, IAsyncEnumerable<Event> events, int batchSize) =>
        Projecting.DriveAsync(writer, events, _unverified, batchSize, Doing, run: null, TestContext.Current.CancellationToken);

    private static (IProjectionWriter Writer, Func<IReadOnlyList<string>> Log) WriterOfKind(string kind, string failOn)
    {
        switch (kind)
        {
            case "rebuild":
                var recorder = new Recorder { FailOn = failOn };
                return (new RebuildWriter(recorder), () => recorder.Log);
            case "resumable":
                var resumable = new ResumableRecorder { FailOn = failOn };
                return (new ResumableWriter(resumable), () => resumable.Log);
            default:
                var transactional = new TransactionalRecorder { FailOn = failOn };
                return (new TransactionalWriter(transactional), () => transactional.Log);
        }
    }

    private static async IAsyncEnumerable<Event> Events(params string[] ids)
    {
        foreach (var id in ids)
        {
            await Task.Yield();
            yield return Stored.Event("/books/42", id, new BookAcquired(id));
        }
    }

    private static async IAsyncEnumerable<Event> FailingEvents(int after, Exception failure)
    {
        for (var index = 0; index < after; index++)
        {
            await Task.Yield();
            yield return Stored.Event("/books/42", index.ToString(CultureInfo.InvariantCulture), new BookAcquired("2001"));
        }

        throw failure;
    }

    // Writes down what happened, and refuses the event it is told to.
    private class Journal
    {
        public List<string> Log { get; } = [];

        public string? FailOn { get; init; }

        public void Apply(Event @event)
        {
            if (@event.Id == FailOn)
            {
                throw new PermanentException($"Refusing {@event.Id}.");
            }

            Log.Add($"apply {@event.Id}");
        }
    }

    private class Recorder : Journal, IProjection
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
        {
            Apply(@event);

            return Task.CompletedTask;
        }
    }

    private sealed class ResumableRecorder : Recorder, IResumableProjection
    {
        public string? Start { get; init; }

        public Exception? SaveFailure { get; init; }

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult(Start);

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken)
        {
            if (SaveFailure is not null)
            {
                throw SaveFailure;
            }

            Log.Add($"checkpoint {eventId}");

            return Task.CompletedTask;
        }
    }

    // Has no ApplyAsync of its own, since a transactional projection applies events only within a
    // transaction.
    private sealed class TransactionalRecorder : Journal, ITransactionalProjection
    {
        public string? Start { get; init; }

        public Exception? BeginFailure { get; init; }

        public Exception? CommitFailure { get; init; }

        public Exception? RollbackFailure { get; init; }

        public Action<CancellationToken>? OnApply { get; init; }

        public CancellationToken BeginToken { get; private set; }

        public CancellationToken ApplyToken { get; set; }

        public CancellationToken RollbackToken { get; set; }

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult(Start);

        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken)
        {
            BeginToken = cancellationToken;
            if (BeginFailure is not null)
            {
                throw BeginFailure;
            }

            Log.Add("begin");

            return Task.FromResult<ITransaction>(new RecordingTransaction(this));
        }
    }

    private sealed class RecordingTransaction(TransactionalRecorder owner) : ITransaction
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
        {
            owner.ApplyToken = cancellationToken;
            owner.OnApply?.Invoke(cancellationToken);
            owner.Apply(@event);

            return Task.CompletedTask;
        }

        public Task CommitAsync(string lastEventId, CancellationToken cancellationToken)
        {
            if (owner.CommitFailure is not null)
            {
                throw owner.CommitFailure;
            }

            owner.Log.Add($"commit {lastEventId}");

            return Task.CompletedTask;
        }

        public Task RollbackAsync(CancellationToken cancellationToken)
        {
            owner.RollbackToken = cancellationToken;
            owner.Log.Add("rollback");

            return owner.RollbackFailure is null ? Task.CompletedTask : throw owner.RollbackFailure;
        }

        public ValueTask DisposeAsync()
        {
            owner.Log.Add("dispose");

            return ValueTask.CompletedTask;
        }
    }

    public sealed record BookAcquired(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.projecting.book-acquired";
    }
}
