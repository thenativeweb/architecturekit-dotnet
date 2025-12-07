using Pulse.Annotations;

namespace Pulse.Publishing;

public interface IEventPublisher
{
    public Task PublishAsync<T>(
        Event<T> @event,
        CancellationToken cancellationToken
    ) where T : class, IEventData;
}

