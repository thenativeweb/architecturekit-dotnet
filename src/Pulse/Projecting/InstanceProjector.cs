namespace Pulse.Projecting;

/// <summary>
///   Projects events to identified projections, usually while observing the event store.
/// </summary>
public class InstanceProjector<T>(
  IInstanceProjectionRepository<T> repository,
  IEnumerable<Type> relevantEventTypes
) : IProjector where T : IInstanceProjection<T>, new()
{
  public async Task Project(Event evnt, CancellationToken cancellationToken)
  {
    if (!relevantEventTypes.Contains(evnt.Data.GetType()))
    {
      return;
    }

    var lastChange = await repository.Get(cancellationToken);

    var change = lastChange is not null
      ? lastChange.Apply(evnt)
      : new T().GetInitialProjectionChange(evnt);

    await repository.Upsert(change, cancellationToken);
  }
}
