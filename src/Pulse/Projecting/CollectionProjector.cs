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
  public async Task Project(Event evnt, CancellationToken cancellationToken)
  {
    if (!relevantEventTypes.Contains(evnt.Data.GetType()))
    {
      return;
    }

    var id = idSelector(evnt);

    var lastChange = await dataStore.GetByIdIfExisting(id, cancellationToken);

    var change = lastChange is not null
      ? lastChange.Apply(evnt)
      : new T().GetInitialProjectionChange(evnt);

    await dataStore.Upsert(change, cancellationToken);
  }
}
