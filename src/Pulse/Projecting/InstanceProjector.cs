using Pulse.Annotations;

namespace Pulse.Projecting;

/// <summary>
///   Projects events to identified projections, usually while observing the event store.
/// </summary>
public class InstanceProjector<T>(
    IInstanceProjectionDataStore<T> dataStore,
    IEnumerable<Type> relevantEventTypes
) : IProjector where T : InstanceProjection<T>, new()
{
    public async Task Project(Event @event, CancellationToken cancellationToken)
    {
        if (!relevantEventTypes.Contains(@event.Data.GetType()))
        {
            return;
        }

        var projection = await dataStore.GetIfExisting(cancellationToken);

        var updatedProjection = (projection ?? new T()).Project(@event);

        await dataStore.Upsert(updatedProjection, cancellationToken);
    }
}

