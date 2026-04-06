using Pulse.Store;

namespace Pulse.Projecting;

/// <summary>
///   Projects events to projections, using data store and reducers provided.
/// </summary>
internal sealed class Projector<TProjection, TId>(
    IProjectionDataStore<TProjection, TId> dataStore,
    IReducerProvider reducerProvider
) : IProjector where TProjection : Projection<TId>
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
            // Check for async reducers first
            case IAsyncCreatingReducer<TProjection, TId, TEvent> asyncCreationReducer:
            {
                var projection = await asyncCreationReducer.Create(@event, cancellationToken);

                await dataStore.Create(projection with { EventMetadata = @event }, cancellationToken);

                break;
            }
            case ICreatingReducer<TProjection, TId, TEvent> creationReducer:
            {
                var projection = creationReducer.Create(@event) with { EventMetadata = @event };

                await dataStore.Create(projection, cancellationToken);

                break;
            }
            case IAsyncUpdatingReducer<TProjection, TId, TEvent> asyncUpdateReducer:
            {
                var id = asyncUpdateReducer.GetId(@event);
                var projection = await dataStore.GetByIdIfExisting(id, cancellationToken);

                if (projection is null)
                {
                    break; // No existing projection to update, skip.
                }

                if (@event.Id <= projection.EventMetadata.Id)
                {
                    break; // Event was already reduced, skip.
                }

                var updated = await asyncUpdateReducer.Apply(projection, @event, cancellationToken);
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
            case IUpdatingReducer<TProjection, TId, TEvent> updateReducer:
            {
                var id = updateReducer.GetId(@event);
                var projection = await dataStore.GetByIdIfExisting(id, cancellationToken);

                if (projection is null)
                {
                    break; // No existing projection to update, skip.
                }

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
            case IAsyncUpsertReducer<TProjection, TId, TEvent> asyncUpsertReducer:
            {
                var id = asyncUpsertReducer.GetId(@event);
                var existingProjection = await dataStore.GetByIdIfExisting(id, cancellationToken);

                if (existingProjection is not null && @event.Id <= existingProjection.EventMetadata.Id)
                {
                    break; // Event was already reduced, skip.
                }

                var projection = await asyncUpsertReducer.Apply(existingProjection, @event, cancellationToken);

                if (existingProjection is null)
                {
                    await dataStore.Create(projection with { EventMetadata = @event }, cancellationToken);
                }
                else
                {
                    await dataStore.Update(projection with { EventMetadata = @event }, cancellationToken);
                }

                break;
            }
            case IUpsertReducer<TProjection, TId, TEvent> upsertReducer:
            {
                var id = upsertReducer.GetId(@event);
                var existingProjection = await dataStore.GetByIdIfExisting(id, cancellationToken);

                if (existingProjection is not null && @event.Id <= existingProjection.EventMetadata.Id)
                {
                    break; // Event was already reduced, skip.
                }

                var projection = upsertReducer.Apply(existingProjection, @event);

                if (existingProjection is null)
                {
                    await dataStore.Create(projection with { EventMetadata = @event }, cancellationToken);
                }
                else
                {
                    await dataStore.Update(projection with { EventMetadata = @event }, cancellationToken);
                }

                break;
            }
        }
    }
}
