using MassTransit;
using Pulse.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Events;
using Pulse.Examples.GraphQlMassTransitMongo.Shared;

namespace Pulse.Examples.GraphQlMassTransitMongo.Domain.EventHandlers;

public class BookRegisteredEventHandler(
    ILogger<BookRegisteredEventHandler> logger
) : IConsumer<IntegrationEvent<BookRegisteredEventV1>>
{
    public async Task Consume(ConsumeContext<IntegrationEvent<BookRegisteredEventV1>> context)
    {
        logger.LogInformation("A new book was registered: {Title}.", context.Message.Event.Data.Title);

        // Simulating external API call etc.
        await Task.Delay(2000, context.CancellationToken);
    }
}
