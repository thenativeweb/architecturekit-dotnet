using EventSourcingDb.Types;
using Pulse.Annotations;
using Pulse.Store;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Replaying;

public class ReplayService<T>(
    IEventStore eventStore
) : IReplayService<T> where T : IReplayable<T>, new()
{
    public async Task<AuditTrailCollection<T>> GetAuditTrail(
        Subject subject,
        CancellationToken cancellationToken
    )
    {
        var events = eventStore.GetEvents(
            subject,
            new ReadEventsOptions(true),
            cancellationToken
        );

        var replay = await Replay<T>.New().ApplyEventStream(events);

        return replay.GetAuditTrail();
    }

    public Task<T> GetCurrentState(
        Subject subject,
        CancellationToken cancellationToken
    )
    {
        return GetAuditTrail(subject, cancellationToken)
            .ContinueWith(
                auditTrail => auditTrail.Result.CurrentState,
                cancellationToken
            );
    }
}
