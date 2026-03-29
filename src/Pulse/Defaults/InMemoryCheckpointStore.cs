using Pulse.Observing;

namespace Pulse.Defaults;

public class InMemoryCheckpointStore : ICheckpointStore
{
    private Checkpoint _checkpoint = new(null);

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

