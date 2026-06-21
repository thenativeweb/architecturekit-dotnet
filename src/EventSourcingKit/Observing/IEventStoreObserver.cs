namespace EventSourcingKit.Observing;

public interface IEventStoreObserver
{
    public IReadOnlyCollection<ObserverState> States { get; }

    public event Action<ObserverState>? StateChanged;

    public Task Start(CancellationToken cancellationToken);
    public Task Stop(CancellationToken cancellationToken);
}
