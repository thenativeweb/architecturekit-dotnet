using Pulse.Store;

namespace Pulse.Projecting;

/// <summary>
///   Projects events to projections, using data store and reducers provided.
/// </summary>
internal class Projector<TProjection, TId>(
    IProjectionDataStore<TProjection, TId> dataStore,
    IReducerDiscovery reducerDiscovery
) : IProjector where TProjection : Projection<TId>, new()
{
    public async Task Project<TEvent>(
        Event<TEvent> @event,
        CancellationToken cancellationToken
    ) where TEvent : class, IEventData
    {
        var reducer = reducerDiscovery.GetReducer<TEvent, TProjection, TId>();

        switch (reducer)
        {
            case ICreationReducer<TEvent, TProjection, TId> creationReducer:
            {
                var projection = creationReducer.Create(@event) with { EventMetadata = @event };

                await dataStore.Update(projection, cancellationToken);

                break;
            }
            case IUpdateReducer<TEvent, TProjection, TId> updateReducer:
            {
                var id = updateReducer.GetId(@event);
                var projection = await dataStore.GetByIdExisting(id, cancellationToken);

                if (@event.Id <= projection.EventMetadata.Id)
                {
                    break; // Event was already reduced, skip.
                }

                var updated = updateReducer.Update(@event, projection) with { EventMetadata = @event };

                await dataStore.Update(updated, cancellationToken);

                break;
            }
            case IDeletionReducer<TEvent, TProjection, TId> deletionReducer:
            {
                var id = deletionReducer.GetId(@event);

                await dataStore.DeleteById(id, cancellationToken);

                break;
            }
        }
    }
}
