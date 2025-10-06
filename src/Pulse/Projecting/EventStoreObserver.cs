using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pulse.Store;

namespace Pulse.Projecting;

internal class EventStoreObserver(
  ILogger<EventStoreObserver> logger,
  IEventStore eventStore,
  IServiceProvider serviceProvider,
  IEnumerable<IProjector> projectors
) : IEventStoreObserver
{
  public Task Start(CancellationToken cancellationToken)
  {
    logger.LogDebug("Starting event observation");

    Task.Run(
      async () =>
      {
        try
        {
          // ToDo: Persist the last processed event id and start from there when restarting
          var events = eventStore.ObserveEvents(
            new Subject("/"),
            cancellationToken: cancellationToken
          );
          await foreach (var evnt in events)
          {
            using var scope = serviceProvider.CreateScope();
            try
            {
              foreach (var projector in projectors)
              {
                await projector.Project(evnt, cancellationToken);
              }
            }
            catch (Exception ex)
            {
              logger.LogError("Error while projecting: {Message}", ex.Message);

              throw;
            }
          }
        }
        catch (Exception ex)
        {
          logger.LogError("Error while processing events: {Message}", ex.Message);

          throw;
        }
      },
      cancellationToken
    );

    return Task.CompletedTask;
  }
}
