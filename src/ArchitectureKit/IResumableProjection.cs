using System.Threading;
using System.Threading.Tasks;

namespace ArchitectureKit;

/// <summary>
/// A projection whose target can hold a checkpoint, but not together with the data, so that it
/// goes on from the checkpoint when it starts again. The checkpoint is written after the data, so
/// after a crash an event may be applied a second time, and <see cref="IProjection.ApplyAsync"/>
/// has to be idempotent.
/// </summary>
public interface IResumableProjection : IProjection
{
    /// <summary>
    /// Gets how many events are applied while catching up before the checkpoint is written. Values
    /// below 1 count as 1, which is the default.
    /// </summary>
    /// <remarks>
    /// Raising the size speeds up a rebuild by orders of magnitude, at the price of applying up to
    /// that many events a second time after a crash. Once the projection has caught up, the
    /// checkpoint is written after every event, whatever the size, since events then arrive one at
    /// a time, and a batch that waited to fill up would hold back events that have arrived.
    /// </remarks>
    int CatchUpBatchSize => 1;

    /// <summary>
    /// Gets the ID of the last event the projection applied, or <see langword="null"/> if it has
    /// applied none yet.
    /// </summary>
    /// <param name="cancellationToken">The token with which the projection is stopped.</param>
    /// <returns>The checkpoint.</returns>
    Task<string?> GetCheckpointAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Saves the ID of the last event the projection applied.
    /// </summary>
    /// <param name="eventId">The ID of the event.</param>
    /// <param name="cancellationToken">The token with which the projection is stopped.</param>
    /// <returns>A task that completes once the checkpoint is saved.</returns>
    Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken);
}
