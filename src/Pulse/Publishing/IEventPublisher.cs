namespace Pulse.Publishing;

public interface IEventPublisher
{
    public Task PublishAsync<TEvent>(
        Event<TEvent> @event,
        CancellationToken cancellationToken
    ) where TEvent : class, IEventData;
}

