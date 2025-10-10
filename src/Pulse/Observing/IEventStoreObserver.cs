namespace Pulse.Observing;

public interface IEventStoreObserver
{
  Task Start(CancellationToken cancellationToken);
}
