using System.Collections;
using Pulse.Annotations;

namespace Pulse.Replaying;

public record AuditTrail<T> : IReadOnlyCollection<StateChange<T>> where T : IReplayable<T>, new()
{
  private readonly IList<StateChange<T>> _auditTrail;

  internal AuditTrail(IEnumerable<StateChange<T>> stateChanges)
  {
    _auditTrail = stateChanges.ToList();
  }
  
  public IEnumerator<StateChange<T>> GetEnumerator() => _auditTrail.GetEnumerator();

  IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

  public int Count => _auditTrail.Count;
  public StateChange<T>? CurrentChange => _auditTrail.LastOrDefault();

  public T CurrentState => CurrentChange is not null ? CurrentChange.State : new T();

}
