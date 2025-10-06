namespace Pulse.Projecting;

/// <summary>
///   Projects events to identified projections, usually while observing the event store.
/// </summary>
public class IdProjector<T, TId>(
  IIdProjectionRepository<T, TId> repository,
  IEnumerable<Type> relevantEventTypes,
  IdSelector<TId> idSelector
) : IProjector where T : IIdProjection<T, TId>, new()
{
  public async Task Project(Event evnt, CancellationToken cancellationToken)
  {
    if (!relevantEventTypes.Contains(evnt.Data.GetType()))
    {
      return;
    }

    var id = idSelector(evnt);

    var lastChange = await repository.MaybeGetById(id, cancellationToken);

    var change = lastChange is not null
      ? lastChange.Apply(evnt)
      : new T().GetInitialProjectionChange(evnt);

    await repository.Upsert(change, cancellationToken);
  }
}
