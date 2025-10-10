using System.Globalization;
using EventSourcingDb.Types;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pulse.Projecting;
using Pulse.Store;

namespace Pulse.Observing;

internal class EventStoreObserver(
  ILogger<EventStoreObserver> logger,
  IEventStore eventStore,
  IServiceProvider serviceProvider,
  IEnumerable<IProjector> projectors
) : IEventStoreObserver
{
  public async Task Start(CancellationToken cancellationToken)
  {
    logger.LogDebug("Starting event observation");

    var lastCheckpoint = await GetLastCheckpoint(cancellationToken);

    ObserveEventStore(lastCheckpoint, cancellationToken);
  }

  private void ObserveEventStore(
    Checkpoint lastCheckpoint,
    CancellationToken cancellationToken
  )
  {
    Task.Run(
      async () =>
      {
        try
        {
          var lastEventId = lastCheckpoint.EventId.ToString(CultureInfo.InvariantCulture);
          var bound = new Bound(lastEventId, BoundType.Inclusive);

          var events = eventStore.ObserveEvents(
            new Subject("/"),
            new ObserveEventsOptions(true, bound),
            cancellationToken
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

              var checkpoint = new Checkpoint(evnt.Id);
              var checkpointStore = scope.ServiceProvider.GetRequiredService<ICheckpointStore>();

              await checkpointStore.StoreCheckpoint(checkpoint, cancellationToken);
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
  }

  private async Task<Checkpoint> GetLastCheckpoint(CancellationToken cancellationToken)
  {
    using var scope = serviceProvider.CreateScope();
    var checkpointStore = scope.ServiceProvider.GetRequiredService<ICheckpointStore>();

    return await checkpointStore.GetLastCheckpoint(cancellationToken);
  }
}
