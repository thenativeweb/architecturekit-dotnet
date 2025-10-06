namespace Pulse.Projecting;

public interface IEventStoreObserver
{
  Task Start(CancellationToken cancellationToken);
}
