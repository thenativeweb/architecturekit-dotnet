using System.Globalization;
using EventSourcingDb.Types;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pulse.Projecting;
using Pulse.Store;

namespace Pulse.Observing;

public class EventStoreObserver(
  ILogger<EventStoreObserver> logger,
  IServiceProvider serviceProvider
) : IEventStoreObserver
{
  public ObserverState State { get; private set; } = new NotStartedYetState();

  private readonly TaskCompletionSource<Exception?> _taskCompletionSource =
    new(TaskCreationOptions.RunContinuationsAsynchronously);

  public Task Completion => _taskCompletionSource.Task;

  public async Task Start(CancellationToken cancellationToken)
  {
    if (State is ObservingState)
    {
      return;
    }

    logger.LogDebug("Starting event observation");
    
    using var scope = serviceProvider.CreateScope();

    var checkpointStore = scope.ServiceProvider.GetRequiredService<ICheckpointStore>();
    var checkpoint = await checkpointStore.GetLastCheckpoint(cancellationToken);

    var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();

    State = new ObservingState();

    ObserveEventStore(eventStore, checkpoint, cancellationToken);
  }

  private void ObserveEventStore(
    IEventStore eventStore,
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
            await ProcessEvent(evnt, cancellationToken);
          }

          if (cancellationToken.IsCancellationRequested)
          {
            _taskCompletionSource.TrySetCanceled(cancellationToken);
            State = new CancelledState();
          }
          else
          {
            _taskCompletionSource.TrySetResult(null);
            State = new CompletedState();
          }
        }
        catch (Exception ex)
        {
          logger.LogError("Error while processing events: {Message}", ex.Message);
          _taskCompletionSource.TrySetException(ex);
          State = new FailedState(ex);
        }
      },
      cancellationToken
    );
  }

  private async Task ProcessEvent(
    Event evnt,
    CancellationToken cancellationToken
  )
  {
    using var scope = serviceProvider.CreateScope();
    var projectors = serviceProvider.GetServices<IProjector>();
    var checkpointStore = scope.ServiceProvider.GetRequiredService<ICheckpointStore>();

    foreach (var projector in projectors)
    {
      await projector.Project(evnt, cancellationToken);
    }

    var checkpoint = new Checkpoint(evnt.Id);

    await checkpointStore.StoreCheckpoint(checkpoint, cancellationToken);
  }
}
