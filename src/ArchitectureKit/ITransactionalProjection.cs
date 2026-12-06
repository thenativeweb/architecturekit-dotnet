using System.Threading;
using System.Threading.Tasks;

namespace ArchitectureKit;

/// <summary>
/// A projection whose target can make data and checkpoint durable together, as a relational
/// database can. It applies events only within a transaction (see <see cref="ITransaction"/>).
/// </summary>
/// <remarks>
/// It is a kind of its own rather than an addition to <see cref="IProjection"/>, since it has no
/// way to apply an event outside of a transaction.
/// </remarks>
public interface ITransactionalProjection
{
    /// <summary>
    /// Gets how many events are applied in one transaction while catching up. Values below 1 count
    /// as 1, which is the default.
    /// </summary>
    /// <remarks>
    /// Raising the size speeds up a rebuild by orders of magnitude, at the price of larger
    /// transactions. Once the projection has caught up, every event is committed on its own,
    /// whatever the size, since events then arrive one at a time, and a transaction that waited to
    /// fill up would hold back events that have arrived.
    /// </remarks>
    int CatchUpBatchSize => 1;

    /// <summary>
    /// Gets the ID of the last event the projection committed, or <see langword="null"/> if it has
    /// committed none yet.
    /// </summary>
    /// <param name="cancellationToken">The token with which the projection is stopped.</param>
    /// <returns>The checkpoint.</returns>
    Task<string?> GetCheckpointAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Begins a transaction, which applies the events of one batch.
    /// </summary>
    /// <param name="cancellationToken">The token with which the projection is stopped.</param>
    /// <returns>The transaction.</returns>
    Task<ITransaction> BeginAsync(CancellationToken cancellationToken);
}
