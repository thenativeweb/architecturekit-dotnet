using System;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;

namespace ArchitectureKit;

/// <summary>
/// One transaction of an <see cref="ITransactionalProjection"/>, which applies the events of one
/// batch, and then makes them durable together with the ID of the last one, or neither.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="RollbackAsync"/> is called after an event fails, but never after
/// <see cref="CommitAsync"/> fails, so a commit that cannot finish has to roll back itself.
/// </para>
/// <para>
/// The transaction is disposed of at the end in any case, after it is committed or rolled back,
/// as a <c>DbTransaction</c> is. A transaction that holds nothing to release needs no
/// <c>DisposeAsync</c> of its own.
/// </para>
/// </remarks>
public interface ITransaction : IAsyncDisposable
{
    /// <summary>
    /// Applies an event, as it is stored, within the transaction.
    /// </summary>
    /// <param name="event">The event.</param>
    /// <param name="cancellationToken">The token with which the projection is stopped.</param>
    /// <returns>A task that completes once the event is applied.</returns>
    Task ApplyAsync(Event @event, CancellationToken cancellationToken);

    /// <summary>
    /// Makes the applied events durable together with the ID of the last one, which is the
    /// checkpoint of the projection from then on.
    /// </summary>
    /// <param name="lastEventId">The ID of the last event applied.</param>
    /// <param name="cancellationToken">The token with which the projection is stopped.</param>
    /// <returns>A task that completes once the transaction is committed.</returns>
    Task CommitAsync(string lastEventId, CancellationToken cancellationToken);

    /// <summary>
    /// Undoes the applied events.
    /// </summary>
    /// <param name="cancellationToken">A token that is never canceled, so that a projection that is stopped still rolls back.</param>
    /// <returns>A task that completes once the transaction is rolled back.</returns>
    Task RollbackAsync(CancellationToken cancellationToken);

    /// <inheritdoc/>
    ValueTask IAsyncDisposable.DisposeAsync() => ValueTask.CompletedTask;
}
