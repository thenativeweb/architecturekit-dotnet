using MediatR;
using Pulse.Examples.RestMediatrPostgres.Domain.WriteModel.Books.Events;
using Pulse.Examples.RestMediatrPostgres.Shared;

namespace Pulse.Examples.RestMediatrPostgres.Domain.EventHandlers;

public class BookRegisteredEventHandler(
    ILogger<BookRegisteredEventHandler> logger
) : INotificationHandler<IntegrationEvent<BookRegisteredEventV1>>
{
    public async Task Handle(
        IntegrationEvent<BookRegisteredEventV1> integrationEvent,
        CancellationToken cancellationToken
    )
    {
        logger.LogInformation($"A new book was registered: {integrationEvent.Event.Data.Title}.");

        // Simulating external API call etc.
        await Task.Delay(2000, cancellationToken);
    }
}

