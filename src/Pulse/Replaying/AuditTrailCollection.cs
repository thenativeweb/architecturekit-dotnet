using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Pulse.Annotations;
using System.Linq;

namespace Pulse.Replaying;

// CA1067 is a false positive for record types which automatically
// implement IEquatable<T> and Equals(). See:
// https://github.com/dotnet/format/issues/2172
#pragma warning disable CA1067
public record AuditTrailCollection<T> : IReadOnlyCollection<StateChange<T>> where T : IReplayable<T>, new()
#pragma warning restore CA1067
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

}
