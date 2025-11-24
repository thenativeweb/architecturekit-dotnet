using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Projecting;

/// <summary>
///   Projects events to collections of projections, usually while observing the event store.
/// </summary>
public class CollectionProjector<T, TId>(
    ICollectionProjectionDataStore<T, TId> dataStore,
    IEnumerable<Type> relevantEventTypes,
    IdSelector<TId> idSelector
) : IProjector where T : ICollectionProjection<T, TId>, new()
{
    public async Task Project(Event @event, CancellationToken cancellationToken)
    {
        if (!relevantEventTypes.Contains(@event.Data.GetType()))
        {
            return;
        }

        var id = idSelector(@event);

        var lastChange = await dataStore.GetByIdIfExisting(id, cancellationToken);

        var change = lastChange is not null
            ? lastChange.Apply(@event)
            : new T().GetInitialProjectionChange(@event);

        await dataStore.Upsert(change, cancellationToken);
    }
}
