using System.Threading;
using System.Threading.Tasks;
using EventSourcingKit.Observing;

namespace EventSourcingKit.Defaults;

public class InMemoryCheckpointStore : ICheckpointStore
{
    private Checkpoint _checkpoint = new();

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

