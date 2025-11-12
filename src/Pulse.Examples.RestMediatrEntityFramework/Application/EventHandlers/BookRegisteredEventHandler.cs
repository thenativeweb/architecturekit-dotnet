using MediatR;
using Pulse.Examples.RestMediatrEntityFramework.Application.Events;

namespace Pulse.Examples.RestMediatrEntityFramework.Application.EventHandlers;

public class BookRegisteredEventHandler(
  ILogger<BookRegisteredEventHandler> logger
) : INotificationHandler<BookRegisteredEventV1>
{
  public async Task Handle(
    BookRegisteredEventV1 @event,
    CancellationToken cancellationToken
  )
  {
    logger.LogInformation($"A new book was registered: {@event.Title}");

    // Simulating external API call etc.
    await Task.Delay(2000, cancellationToken);
  }
}
