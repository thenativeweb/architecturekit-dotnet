using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;

namespace ArchitectureKit;

/// <summary>
/// A projection, which applies events to a read model. It keeps no checkpoint, so it is rebuilt
/// from the first event every time it starts, which is right for a view kept in memory.
/// </summary>
/// <remarks>
/// A projection whose target can hold a checkpoint is an <see cref="IResumableProjection"/>, and
/// one whose target can make data and checkpoint durable together is an
/// <see cref="ITransactionalProjection"/>. The method that drives a projection tells how it is
/// driven, so that the kind is always written in the code, such as
/// <see cref="Store.CatchUpProjectionAsync"/> or <see cref="Store.CatchUpResumableProjectionAsync"/>.
/// </remarks>
public interface IProjection
{
    /// <summary>
    /// Applies an event, as it is stored.
    /// </summary>
    /// <param name="event">The event.</param>
    /// <param name="cancellationToken">The token with which the projection is stopped.</param>
    /// <returns>A task that completes once the event is applied.</returns>
    Task ApplyAsync(Event @event, CancellationToken cancellationToken);
}
