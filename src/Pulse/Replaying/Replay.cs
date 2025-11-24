using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Pulse.Annotations;

namespace Pulse.Replaying;

internal class Replay<T> where T : IReplayable<T>, new()
{
    private readonly IList<StateChange<T>> _auditTrail = [];

    private Replay() { }

    public static Replay<T> New() => new();

    public static Replay<T> FromSnapshot(T snapshot)
    {
        // ToDo: Implement logic to create an AuditTrailCollection from a snapshot
        throw new NotImplementedException();
    }

    public async Task<Replay<T>> ApplyEventStream(IAsyncEnumerable<Event> events)
    {
        await foreach (var @event in events)
        {
            var newState = _auditTrail.LastOrDefault() is StateChange<T> lastChange
                ? lastChange.Apply(@event)
                : new T().GetInitialChange(@event);

            _auditTrail.Add(newState);
        }

        return this;
    }

    public AuditTrailCollection<T> GetAuditTrail() => new(_auditTrail);
}
