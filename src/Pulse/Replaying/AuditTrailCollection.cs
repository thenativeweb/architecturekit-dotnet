using System.Collections;
using System.Linq;
using Pulse.Annotations;

namespace Pulse.Replaying;

public record AuditTrailCollection<T> : IReadOnlyCollection<StateChange<T>>, System.IEquatable<AuditTrailCollection<T>> where T : IReplayable<T>, new()
{
  private readonly IList<StateChange<T>> _auditTrail;

  internal AuditTrailCollection(IEnumerable<StateChange<T>> stateChanges)
  {
    _auditTrail = [.. stateChanges];
  }

  public IEnumerator<StateChange<T>> GetEnumerator() => _auditTrail.GetEnumerator();

  IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

  public int Count => _auditTrail.Count;
  public StateChange<T>? CurrentChange => _auditTrail.LastOrDefault();

  public T CurrentState => CurrentChange is not null ? CurrentChange.State : new T();

  public override bool Equals(object? obj)
  {
    return obj is AuditTrailCollection<T> other && Equals(other);
  }

  public virtual bool Equals(AuditTrailCollection<T>? other)
  {
    if (ReferenceEquals(this, other))
    {
      return true;
    }

    if (other is null)
    {
      return false;
    }

    return _auditTrail.SequenceEqual(other._auditTrail);
  }

  public override int GetHashCode()
  {
    var hash = new System.HashCode();
    foreach (var item in _auditTrail)
    {
      hash.Add(item);
    }
    return hash.ToHashCode();
  }
}
