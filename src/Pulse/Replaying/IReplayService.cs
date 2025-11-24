using Pulse.Annotations;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Replaying;

public interface IReplayService<T> where T : IReplayable<T>, new()
{
    public Task<AuditTrailCollection<T>> GetAuditTrail(
        Subject subject,
        CancellationToken cancellationToken
    );
    public Task<T> GetCurrentState(
        Subject subject,
        CancellationToken cancellationToken
    );
}
