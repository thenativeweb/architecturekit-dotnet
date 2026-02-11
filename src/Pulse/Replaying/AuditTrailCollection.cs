using System.Collections;

namespace Pulse.Replaying;

public record AuditTrailCollection<TState> : IReadOnlyCollection<StateChange<TState>>
{
    private readonly IList<StateChange<TState>> _auditTrail;

    internal AuditTrailCollection(IEnumerable<StateChange<TState>> stateChanges)
    {
        _auditTrail = [.. stateChanges];
    }

    public IEnumerator<StateChange<TState>> GetEnumerator() => _auditTrail.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public int Count => _auditTrail.Count;
    public StateChange<TState>? CurrentChange => _auditTrail.LastOrDefault();

    public TState? CurrentState => CurrentChange.State;
}
