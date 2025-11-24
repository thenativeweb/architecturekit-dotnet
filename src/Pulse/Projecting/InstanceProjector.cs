using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Projecting;

/// <summary>
///   Projects events to identified projections, usually while observing the event store.
/// </summary>
public class InstanceProjector<T>(
    IInstanceProjectionDataStore<T> dataStore,
    IEnumerable<Type> relevantEventTypes
) : IProjector where T : IInstanceProjection<T>, new()
{
    public async Task Project(Event @event, CancellationToken cancellationToken)
    {
        if (!relevantEventTypes.Contains(@event.Data.GetType()))
        {
            return;
        }

        var lastChange = await dataStore.GetIfExisting(cancellationToken);

        var change = lastChange is not null
            ? lastChange.Apply(@event)
            : new T().GetInitialProjectionChange(@event);

        await dataStore.Upsert(change, cancellationToken);
    }
}
