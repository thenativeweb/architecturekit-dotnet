using Pulse.Store;

namespace Pulse.Projecting;

/// <summary>
///   Projects events to projections, using data store and reducers provided.
/// </summary>
internal class Projector<TProjection, TId>(
    IProjectionDataStore<TProjection, TId> dataStore,
    IReducerProvider reducerProvider
) : IProjector where TProjection : Projection<TId>, new()
{
    public async Task Project<TEvent>(
        Event<TEvent> @event,
        CancellationToken cancellationToken
    ) where TEvent : class, IEventData
    {
        var reducer = reducerProvider.GetReducer<TProjection, TId, TEvent>();

        if (reducer is null)
        {
            return;
        }

        switch (reducer)
        {
            case ICreationReducer<TProjection, TId, TEvent> creationReducer:
            {
                var projection = creationReducer.Create(@event) with { EventMetadata = @event };

                await dataStore.Update(projection, cancellationToken);

                break;
            }
            case IUpdateReducer<TProjection, TId, TEvent> updateReducer:
            {
                var id = updateReducer.GetId(@event);
                var projection = await dataStore.GetByIdExisting(id, cancellationToken);

                if (@event.Id <= projection.EventMetadata.Id)
                {
                    break; // Event was already reduced, skip.
                }

                var updated = updateReducer.Update(projection, @event) with { EventMetadata = @event };

                await dataStore.Update(updated, cancellationToken);

                break;
            }
            case IDeletionReducer<TProjection, TId, TEvent> deletionReducer:
            {
                var id = deletionReducer.GetId(@event);

                await dataStore.DeleteById(id, cancellationToken);

                break;
            }
        }
    }
}
