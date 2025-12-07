namespace Pulse.Projecting;

/// <summary>
///   Projects events to collections of projections, usually while observing the event store.
/// </summary>
public class CollectionProjector<T, TId>(
    ICollectionProjectionDataStore<T, TId> dataStore,
    IEnumerable<Type> relevantEventTypes,
    IdSelector<TId> idSelector
) : IProjector where T : CollectionProjection<T, TId>, new()
{
    public async Task Project(Event @event, CancellationToken cancellationToken)
    {
        if (!relevantEventTypes.Contains(@event.Data.GetType()))
        {
            return;
        }

        var id = idSelector(@event);

        var projection = await dataStore.GetByIdIfExisting(id, cancellationToken);

        var updatedProjection = (projection ?? new T()).Project(@event);

        await dataStore.Upsert(updatedProjection, cancellationToken);
    }
}

