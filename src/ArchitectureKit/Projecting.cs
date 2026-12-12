using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;

namespace ArchitectureKit;

// Drives a projection: it applies the events of a stream in batches, and commits each batch with
// the ID of its last event, as the writer of the projection does that (see IProjectionWriter).
internal static class Projecting
{
    // A projection that announces nonsense is corrected rather than trusted.
    public static int BatchSizeOf(int announced) => Math.Max(announced, 1);

    // Turns a checkpoint into a lower bound that leaves out the event it names, which has been
    // applied already.
    public static Bound? BoundAfter(string? checkpoint) => checkpoint is null ? null : new Bound(checkpoint, BoundType.Exclusive);

    // Applies the events in batches and returns the ID of the last one it applied, or null if
    // there was none. Every event is verified before it is applied, and every batch that is
    // committed is recorded on the given run, if there is one.
    //
    // A batch is rolled back when the stream breaks off, an event fails its verification, the
    // projection fails to apply an event, or the drive is canceled, so that no part of a batch is
    // committed. A failure of applying an event names the event, and a failure of the rollback
    // comes alongside the failure that caused it, never instead of it (see
    // ProjectionFailedException). Anything else, such as a failure of beginning or committing,
    // comes unchanged, unless the caller has canceled: then a failure of applying, beginning, or
    // committing is taken for a cancellation (see ApplyAsync and StepAsync).
    public static async Task<string?> DriveAsync(
        IProjectionWriter writer,
        IAsyncEnumerable<Event> events,
        Action<Event> verify,
        int batchSize,
        string doing,
        ProjectionRun? run,
        CancellationToken cancellationToken)
    {
        string? lastEventId = null;

        // The ID of the last event of the open batch, which is null as long as no batch is open.
        string? uncommitted = null;
        var inBatch = 0;

        var stream = events.GetAsyncEnumerator(cancellationToken);
        await using (stream.ConfigureAwait(false))
        {
            while (true)
            {
                Event @event;
                try
                {
                    // A canceled drive fails before it asks for the next event, so that one that
                    // is canceled after its last event does not end as if it were complete.
                    if (cancellationToken.IsCancellationRequested)
                    {
                        throw DatabaseFailures.Canceled(doing, cancellationToken);
                    }

                    if (!await Store.MoveNextAsync(stream, doing, cancellationToken).ConfigureAwait(false))
                    {
                        break;
                    }

                    @event = stream.Current;
                    verify(@event);
                }
                catch (Exception failure) when (uncommitted is not null)
                {
                    if (await TryRollbackAsync(writer).ConfigureAwait(false) is { } rollbackFailure)
                    {
                        throw ProjectionFailedException.WithRollbackFailure(failure, rollbackFailure);
                    }

                    throw;
                }

                if (uncommitted is null)
                {
                    await StepAsync(() => writer.BeginAsync(cancellationToken), doing, cancellationToken).ConfigureAwait(false);
                }

                await ApplyAsync(writer, @event, doing, cancellationToken).ConfigureAwait(false);

                lastEventId = @event.Id;
                uncommitted = @event.Id;
                inBatch++;

                if (inBatch < batchSize)
                {
                    continue;
                }

                await StepAsync(() => writer.CommitAsync(uncommitted, cancellationToken), doing, cancellationToken).ConfigureAwait(false);
                run?.Committed(uncommitted);
                uncommitted = null;
                inBatch = 0;
            }
        }

        if (uncommitted is not null)
        {
            await StepAsync(() => writer.CommitAsync(uncommitted, cancellationToken), doing, cancellationToken).ConfigureAwait(false);
            run?.Committed(uncommitted);
        }

        // The stream may have ended just as the drive was canceled, which is reported as well,
        // although the last batch is committed, so that the caller never takes a canceled drive
        // for a complete one.
        if (cancellationToken.IsCancellationRequested)
        {
            throw DatabaseFailures.Canceled(doing, cancellationToken);
        }

        return lastEventId;
    }

    // Applies an event, and rolls the batch back if that fails. A failure names the event. Once the
    // caller has canceled, any failure of the projection is taken for a cancellation, as reading
    // and waiting take it, and as StepAsync takes the failure of any other step of the projection,
    // since a projection that is stopped may report the cancellation wrapped in an exception of
    // its own, or in words of its own, as a database does. The failure that names the event comes
    // as the inner exception of the cancellation, so that the event is not lost. A failure of the
    // rollback keeps it a failure, so that the rollback failure is not hidden behind a
    // cancellation.
    private static async Task ApplyAsync(IProjectionWriter writer, Event @event, string doing, CancellationToken cancellationToken)
    {
        try
        {
            await writer.ApplyAsync(@event, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            var rollbackFailure = await TryRollbackAsync(writer).ConfigureAwait(false);
            var projectionFailure = ProjectionFailedException.AtEvent(@event.Id, failure, rollbackFailure);

            if (cancellationToken.IsCancellationRequested && rollbackFailure is null)
            {
                throw DatabaseFailures.Canceled(doing, cancellationToken, projectionFailure);
            }

            throw projectionFailure;
        }
    }

    // Runs a step of the projection other than applying an event, such as reading the checkpoint,
    // beginning a transaction, or committing one, which saves the checkpoint of a resumable
    // projection. Once the caller has canceled, its failure is taken for a cancellation, as one of
    // applying an event is (see ApplyAsync), with the failure as the inner exception. Nothing is
    // rolled back: nothing is open before reading the checkpoint or beginning, and a commit that
    // fails has to roll back itself (see TransactionalWriter).
    public static async Task StepAsync(Func<Task> step, string doing, CancellationToken cancellationToken)
    {
        try
        {
            await step().ConfigureAwait(false);
        }
        catch (Exception failure) when (cancellationToken.IsCancellationRequested)
        {
            throw DatabaseFailures.Canceled(doing, cancellationToken, failure);
        }
    }

    // Rolls back, and returns the failure of the rollback rather than throwing it, so that it is
    // reported alongside the failure that caused the rollback.
    private static async Task<Exception?> TryRollbackAsync(IProjectionWriter writer)
    {
        try
        {
            await writer.RollbackAsync().ConfigureAwait(false);

            return null;
        }
        catch (Exception rollbackFailure)
        {
            return rollbackFailure;
        }
    }
}
