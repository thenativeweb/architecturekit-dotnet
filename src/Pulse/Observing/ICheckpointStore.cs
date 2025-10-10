namespace Pulse.Observing;

public interface ICheckpointStore
{
  Task StoreCheckpoint(
    Checkpoint checkpoint,
    CancellationToken cancellationToken
  );

  Task<Checkpoint> GetLastCheckpoint(CancellationToken cancellationToken);
}
