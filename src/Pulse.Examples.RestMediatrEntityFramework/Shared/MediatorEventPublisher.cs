using MediatR;
using Pulse.Annotations;
using Pulse.Publishing;

namespace Pulse.Examples.RestMediatrEntityFramework.Shared;

public class MediatorEventPublisher(
    IMediator mediator
) : IEventPublisher
{
    public async Task PublishAsync<T>(
        Event<T> @event,
        CancellationToken cancellationToken
    ) where T : class, IEventData
    {
        var integrationEvent = new IntegrationEvent<T> { Event = @event };

        await mediator.Publish(integrationEvent, cancellationToken);
    }
}

