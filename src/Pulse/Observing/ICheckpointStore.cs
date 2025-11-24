using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Observing;

public interface ICheckpointStore
{
    public Task StoreCheckpoint(
        Checkpoint checkpoint,
        CancellationToken cancellationToken
    );

    public Task<Checkpoint> GetLastCheckpoint(CancellationToken cancellationToken);
}
