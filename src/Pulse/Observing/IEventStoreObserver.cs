namespace Pulse.Observing;

public interface IEventStoreObserver
{
    public Task Start(CancellationToken cancellationToken);
    public Task Stop(CancellationToken cancellationToken);
}
