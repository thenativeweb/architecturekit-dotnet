using Pulse.Store;

namespace Pulse.Projecting;

/// <summary>
///   Projects events to projections, using data store and reducers provided.
/// </summary>
internal sealed class Projector<TProjection, TId>(
    IProjectionDataStore<TProjection, TId> dataStore,
    IReducerProvider reducerProvider
) : IProjector where TProjection : Projection<TId>, new()
{
    public async Task Project<TEvent>(
        Event<TEvent> @event,
        CancellationToken cancellationToken
    ) where TEvent : class, IEventData
    {
        var reducer = reducerProvider.GetProjectionReducer<TProjection, TId, TEvent>();
        if (reducer is null)
        {
            return;
        }

        switch (reducer)
        {
            case ICreatingReducer<TProjection, TId, TEvent> creationReducer:
            {
                var projection = creationReducer.Create(@event) with { EventMetadata = @event };

                await dataStore.Create(projection, cancellationToken);

                break;
            }
            case IUpdatingReducer<TProjection, TId, TEvent> updateReducer:
            {
                var id = updateReducer.GetId(@event);
                var projection = await dataStore.GetByIdIfExisting(id, cancellationToken);

                if (@event.Id <= projection.EventMetadata.Id)
                {
                    break; // Event was already reduced, skip.
                }

                var updated = updateReducer.Apply(projection, @event);
                if (updated is null)
                {
                    await dataStore.DeleteById(id, cancellationToken);
                }
                else
                {
                    await dataStore.Update(updated with { EventMetadata = @event }, cancellationToken);
                }

                break;
            }
        }
    }
}
