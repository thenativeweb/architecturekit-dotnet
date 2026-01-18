using MassTransit;
using Pulse.Annotations;
using Pulse.Publishing;

namespace Pulse.Examples.GraphQlMassTransitMongo.Shared;

public class MassTransitEventPublisher(
    IPublishEndpoint publishEndpoint
) : IEventPublisher
{
    public async Task PublishAsync<T>(
        Event<T> @event,
        CancellationToken cancellationToken
    ) where T : class, IEventData
    {
        var integrationEvent = new IntegrationEvent<T> { Event = @event };

        await publishEndpoint.Publish(integrationEvent, cancellationToken);
    }
}
