using MassTransit;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Events;
using Pulse.Examples.GraphQlMassTransitMongo.Shared;

namespace Pulse.Examples.GraphQlMassTransitMongo.Application.Books.EventHandlers;

public class BookRegisteredEventHandler(
    ILogger<BookRegisteredEventHandler> logger
) : IConsumer<IntegrationEvent<BookRegisteredEventV1>>
{
    public async Task Consume(ConsumeContext<IntegrationEvent<BookRegisteredEventV1>> context)
    {
        var integrationEvent = context.Message;
        logger.LogInformation($"A new book was registered: {integrationEvent.Event.Data.Title}.");

        // Simulating external API call etc.
        await Task.Delay(2000, context.CancellationToken);
    }
}
