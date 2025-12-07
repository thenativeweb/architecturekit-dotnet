namespace Pulse.Observing;

public interface IEventStoreObserver
{
    public Task Start(CancellationToken cancellationToken);
}

