using System;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;

namespace ArchitectureKit;

// Hides the three kinds of projections behind one shape, so that the drive does not have to tell
// them apart (see Projecting).
internal interface IProjectionWriter
{
    Task<string?> GetCheckpointAsync(CancellationToken cancellationToken);

    Task BeginAsync(CancellationToken cancellationToken);

    Task ApplyAsync(Event @event, CancellationToken cancellationToken);

    Task CommitAsync(string lastEventId, CancellationToken cancellationToken);

    // Takes no token, since a projection that is stopped has to roll back all the same.
    Task RollbackAsync();
}

// Keeps no checkpoint, so every start reads from the first event. Within a run, it remembers the
// last event it applied, so that catching up again after reading failed does not apply any event
// twice.
internal sealed class RebuildWriter(IProjection projection) : IProjectionWriter
{
    private string? _lastApplied;

    public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult(_lastApplied);

    public Task BeginAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task ApplyAsync(Event @event, CancellationToken cancellationToken)
    {
        await projection.ApplyAsync(@event, cancellationToken).ConfigureAwait(false);

        _lastApplied = @event.Id;
    }

    public Task CommitAsync(string lastEventId, CancellationToken cancellationToken) => Task.CompletedTask;

    // Nothing was begun, so there is nothing to undo.
    public Task RollbackAsync() => Task.CompletedTask;
}

// Writes the checkpoint after the data, not with it. Within a run, it remembers the last event it
// applied, as RebuildWriter does, so that catching up again after reading failed goes on from
// there, rather than from a checkpoint that a batch cut short did not get to save.
internal sealed class ResumableWriter(IResumableProjection projection) : IProjectionWriter
{
    private string? _lastApplied;

    public async Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) =>
        _lastApplied ?? await projection.GetCheckpointAsync(cancellationToken).ConfigureAwait(false);

    public Task BeginAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task ApplyAsync(Event @event, CancellationToken cancellationToken)
    {
        await projection.ApplyAsync(@event, cancellationToken).ConfigureAwait(false);

        _lastApplied = @event.Id;
    }

    public Task CommitAsync(string lastEventId, CancellationToken cancellationToken) => projection.SaveCheckpointAsync(lastEventId, cancellationToken);

    // The data is written already, and only the checkpoint is missing, so there is nothing to undo.
    // That is what makes this kind apply an event at least once across a crash.
    public Task RollbackAsync() => Task.CompletedTask;
}

// Keeps data and checkpoint in step, with one transaction per batch, which it disposes of once
// the transaction is committed or rolled back.
internal sealed class TransactionalWriter(ITransactionalProjection projection) : IProjectionWriter
{
    private ITransaction? _transaction;

    public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => projection.GetCheckpointAsync(cancellationToken);

    public async Task BeginAsync(CancellationToken cancellationToken)
    {
        _transaction = await projection.BeginAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task ApplyAsync(Event @event, CancellationToken cancellationToken) =>
        Open().ApplyAsync(@event, cancellationToken);

    // A commit that fails is not rolled back, since it has to roll back itself if it cannot finish.
    // The transaction is disposed of as await using disposes of it, so that a failure of disposing
    // replaces one of committing, as it does for a DbTransaction.
    public async Task CommitAsync(string lastEventId, CancellationToken cancellationToken)
    {
        var transaction = Open();
        _transaction = null;

        await using (transaction.ConfigureAwait(false))
        {
            await transaction.CommitAsync(lastEventId, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task RollbackAsync()
    {
        if (_transaction is not { } transaction)
        {
            return;
        }

        _transaction = null;

        await using (transaction.ConfigureAwait(false))
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    // The drive begins a transaction before it applies or commits anything, so a missing one is a
    // mistake in the kit.
    private ITransaction Open() =>
        _transaction ?? throw new InvalidOperationException("There is no open transaction.");
}
