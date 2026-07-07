using System.Threading;
using System.Threading.Tasks;
using EventSourcingKit.Store;

namespace EventSourcingKit.Projecting;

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
            case IAsyncCreateReducer<TProjection, TId, TEvent> asyncCreateReducer:
            {
                var projection = await asyncCreateReducer.Create(@event, cancellationToken).ConfigureAwait(false);

                var existingProjection = await dataStore.GetByIdIfExisting(projection.Id, cancellationToken).ConfigureAwait(false);
                if (existingProjection is not null)
                {
                    break; // Projection already exists, skip creation.
                }

                await dataStore.Create(projection with { EventMetadata = @event }, cancellationToken).ConfigureAwait(false);

                break;
            }
            case ICreateReducer<TProjection, TId, TEvent> createReducer:
            {
                var projection = createReducer.Create(@event) with { EventMetadata = @event };

                var existingProjection = await dataStore.GetByIdIfExisting(projection.Id, cancellationToken).ConfigureAwait(false);
                if (existingProjection is not null)
                {
                    break; // Projection already exists, skip creation.
                }

                await dataStore.Create(projection with { EventMetadata = @event }, cancellationToken).ConfigureAwait(false);

                break;
            }
            case IAsyncUpdateReducer<TProjection, TId, TEvent> asyncUpdateReducer:
            {
                var id = asyncUpdateReducer.GetId(@event);

                var projection = await dataStore.GetByIdIfExisting(id, cancellationToken).ConfigureAwait(false);
                if (projection is null)
                {
                    break; // No existing projection to update, skip.
                }

                if (@event.Id <= projection.EventMetadata.Id)
                {
                    break; // Event was already reduced, skip.
                }

                var updated = await asyncUpdateReducer.Apply(projection, @event, cancellationToken).ConfigureAwait(false);

                await dataStore.Update(updated with { EventMetadata = @event }, cancellationToken).ConfigureAwait(false);

                break;
            }
            case IUpdateReducer<TProjection, TId, TEvent> updateReducer:
            {
                var id = updateReducer.GetId(@event);

                var projection = await dataStore.GetByIdIfExisting(id, cancellationToken).ConfigureAwait(false);
                if (projection is null)
                {
                    break; // No existing projection to update, skip.
                }

                if (@event.Id <= projection.EventMetadata.Id)
                {
                    break; // Event was already reduced, skip.
                }

                var updated = updateReducer.Apply(projection, @event);

                await dataStore.Update(updated with { EventMetadata = @event }, cancellationToken).ConfigureAwait(false);

                break;
            }
            case IDeleteReducer<TProjection, TId, TEvent> deleteReducer:
            {
                var id = deleteReducer.GetId(@event);

                var projection = await dataStore.GetByIdIfExisting(id, cancellationToken).ConfigureAwait(false);
                if (projection is null)
                {
                    break; // No existing projection to delete, skip.
                }

                await dataStore.DeleteById(id, cancellationToken).ConfigureAwait(false);

                break;
            }
            case IAsyncUpsertReducer<TProjection, TId, TEvent> asyncUpsertReducer:
            {
                var id = asyncUpsertReducer.GetId(@event);
                var existingProjection = await dataStore.GetByIdIfExisting(id, cancellationToken).ConfigureAwait(false);

                if (existingProjection is not null && @event.Id <= existingProjection.EventMetadata.Id)
                {
                    break; // Event was already reduced, skip.
                }

                var projection = await asyncUpsertReducer.Apply(existingProjection, @event, cancellationToken).ConfigureAwait(false);

                if (existingProjection is null)
                {
                    await dataStore.Create(projection with { EventMetadata = @event }, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await dataStore.Update(projection with { EventMetadata = @event }, cancellationToken).ConfigureAwait(false);
                }

                break;
            }
            case IUpsertReducer<TProjection, TId, TEvent> upsertReducer:
            {
                var id = upsertReducer.GetId(@event);
                var existingProjection = await dataStore.GetByIdIfExisting(id, cancellationToken).ConfigureAwait(false);

                if (existingProjection is not null && @event.Id <= existingProjection.EventMetadata.Id)
                {
                    break; // Event was already reduced, skip.
                }

                var projection = upsertReducer.Apply(existingProjection, @event);

                if (existingProjection is null)
                {
                    await dataStore.Create(projection with { EventMetadata = @event }, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await dataStore.Update(projection with { EventMetadata = @event }, cancellationToken).ConfigureAwait(false);
                }

                break;
            }
        }
    }
}
