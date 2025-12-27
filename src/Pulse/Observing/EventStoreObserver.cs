using System.Globalization;
using EventSourcingDb.Types;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pulse.Projecting;
using Pulse.Publishing;
using Pulse.Store;

namespace Pulse.Observing;

public class EventStoreObserver(
    ILogger<EventStoreObserver> logger,
    IServiceProvider serviceProvider
) : IEventStoreObserver
{
    private readonly List<ObserverState> _states = [new NotStartedYetState()];

    public IReadOnlyCollection<ObserverState> States => _states.AsReadOnly();

    private TaskCompletionSource<Exception?>? _taskCompletionSource;

    public Task Completion => _taskCompletionSource?.Task ??
                              throw new InvalidOperationException("Observer has not been started yet.");

    public async Task Start(CancellationToken cancellationToken)
    {
        if (_states.Last() is ObservingState)
        {
            return;
        }

        logger.LogDebug("Starting event observation");

        using var scope = serviceProvider.CreateScope();

        var checkpointStore = scope.ServiceProvider.GetRequiredService<ICheckpointStore>();
        var checkpoint = await checkpointStore.GetLastCheckpoint(cancellationToken);

        var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();

        ObserveEventStore(eventStore, checkpoint, cancellationToken);
    }

    private void ObserveEventStore(
        IEventStore eventStore,
        Checkpoint lastCheckpoint,
        CancellationToken cancellationToken
    )
    {
        _states.Add(new ObservingState());
        _taskCompletionSource =
            new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);

        Task.Run(
            async () =>
            {
                try
                {
                    var lastEventId = lastCheckpoint.EventId.ToString(CultureInfo.InvariantCulture);
                    var bound = new Bound(lastEventId, BoundType.Inclusive);
                    var subject = new Subject("/");

                    logger.LogDebug("Observing from event id: {EventId} on {subject}", lastEventId, subject);

                    var events = eventStore.ObserveEvents(
                        subject,
                        new ObserveEventsOptions(true, bound),
                        cancellationToken
                    );
                    await foreach (var @event in events)
                    {
                        logger.LogDebug("Processing event {EventId}", @event.Id);
                        await ProcessEvent(@event, cancellationToken);
                    }

                    if (cancellationToken.IsCancellationRequested)
                    {
                        _taskCompletionSource.TrySetCanceled(cancellationToken);
                        _states.Add(new CancelledState());
                    }
                    else
                    {
                        _taskCompletionSource.TrySetResult(null);
                        _states.Add(new CompletedState());
                    }
                }
                catch (Exception ex) when (ex is not TaskCanceledException)
                {
                    logger.LogError("Error while processing events: {Message}", ex.Message);
                    _taskCompletionSource.TrySetException(ex);
                    _states.Add(new FailedState(ex));
                }
            },
            cancellationToken
        );
    }

    private async Task ProcessEvent(
        Event @event,
        CancellationToken cancellationToken
    )
    {
        using var scope = serviceProvider.CreateScope();
        var projectors = scope.ServiceProvider.GetServices<IProjector>();
        var publisher = scope.ServiceProvider.GetService<IEventPublisher>();
        var checkpointStore = scope.ServiceProvider.GetRequiredService<ICheckpointStore>();

        foreach (var projector in projectors)
        {
            var projectorType = projector.GetType().FullName;

            logger.LogInformation("Projecting event {EventId} with {ProjectorType}", @event.Id, projectorType);

            await projector.Project(@event, cancellationToken);
        }

        // ToDo: Deal with exceptions? At least once at most once delivery semantics?
        if (publisher is not null)
        {
            var genericEvent = GetGenericEvent(@event);

            await publisher.PublishAsync(genericEvent, cancellationToken);
        }

        var checkpoint = new Checkpoint(@event.Id);

        await checkpointStore.StoreCheckpoint(checkpoint, cancellationToken);
    }

    private static dynamic GetGenericEvent(Event @event)
    {
        var eventType = @event.Data.GetType();
        var genericEventType = typeof(Event<>).MakeGenericType(eventType);

        var genericEvent = Activator.CreateInstance(genericEventType, @event);
        if (genericEvent is null)
        {
            throw new InvalidOperationException($"Could not create generic event of type {genericEventType.FullName}");
        }

        return genericEvent;
    }
}

