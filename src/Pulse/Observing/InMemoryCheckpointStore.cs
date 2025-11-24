using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Observing;

public class InMemoryCheckpointStore : ICheckpointStore
{
    private Checkpoint _checkpoint = new(0);

    public Task StoreCheckpoint(
        Checkpoint checkpoint,
        CancellationToken cancellationToken
    )
    {
        _checkpoint = checkpoint;

        return Task.CompletedTask;
    }

    public Task<Checkpoint> GetLastCheckpoint(
        CancellationToken cancellationToken
    ) => Task.FromResult(_checkpoint);
}
