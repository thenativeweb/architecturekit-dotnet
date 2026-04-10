using System.Collections.Concurrent;
using EventSourcingDb.Types;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pulse.Projecting;
using Pulse.Store;

namespace Pulse.Observing;

internal static class ProjectorTypeNameCache
{
    private static readonly ConcurrentDictionary<Type, string> Names = new();

    public static string GetDisplayName(Type type)
    {
        return Names.GetOrAdd(type, static t => t.IsGenericType
            ? $"{t.GetGenericTypeDefinition().FullName}<{string.Join(", ", t.GetGenericArguments().Select(a => a.FullName))}>"
            : t.FullName ?? t.Name
        );
    }
}

public class EventStoreObserver(
    ILogger<EventStoreObserver> logger,
    IServiceProvider serviceProvider,
    ObservationRetryPolicy policy
) : IEventStoreObserver
{
    private readonly ConcurrentQueue<ObserverState> _states = new(new[] { new NotYetStartedState() });

    public IReadOnlyCollection<ObserverState> States => _states.ToArray();

    public event Action<ObserverState>? StateChanged;

    private void AddState(ObserverState state)
    {
        _states.Enqueue(state);
        StateChanged?.Invoke(state);
    }

    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private Task? _observerTask;

    public async Task Start(CancellationToken cancellationToken)
    {
        if (_states.LastOrDefault() is ObservingState)
        {
            return;
        }

        logger.LogDebug("Starting event observation");

        using var scope = serviceProvider.CreateScope();
        var checkpointStore = scope.ServiceProvider.GetRequiredService<ICheckpointStore>();
        var checkpoint = await checkpointStore.GetLastCheckpoint(cancellationToken).ConfigureAwait(false);
        var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();

        ObserveEventStoreWithReconnect(eventStore, checkpoint);
    }

    private void ObserveEventStoreWithReconnect(
        IEventStore eventStore,
        Checkpoint initialCheckpoint
    )
    {
        AddState(new ObservingState());

        // The worker lifetime is bound to this observer instance (Start/Stop),
        // not to the caller of Start. The incoming cancellationToken only
        // guards the synchronous setup phase in Start (checkpoint load);
        // once the worker is running, only _cancellationTokenSource ends it.
        _observerTask = Task.Run(
            async () =>
            {
                var checkpoint = initialCheckpoint;
                var subject = new Subject("/");
                var retryAttempts = 0;

                while (!_cancellationTokenSource.IsCancellationRequested)
                {
                    var eventIdToObserveFrom = checkpoint.EventId is null ? 0 : checkpoint.EventId.Value + 1;
                    uint? currentEventId = null;
                    var bound = new Bound(eventIdToObserveFrom.ToString(), BoundType.Inclusive);

                    logger.LogDebug("Observing from event id {EventId} on {Subject}.", eventIdToObserveFrom, subject);

                    try
                    {
                        var events = eventStore.ObserveEvents(
                            subject,
                            new ObserveEventsOptions(true, bound),
                            _cancellationTokenSource.Token
                        );

                        await foreach (var @event in events.ConfigureAwait(false))
                        {
                            logger.LogDebug("Start processing event {EventId}.", @event.Id);
                            currentEventId = @event.Id;
                            checkpoint = await ProcessEvent(@event, _cancellationTokenSource.Token).ConfigureAwait(false);
                            if (retryAttempts > 0)
                            {
                                AddState(new ObservingState());
                            }
                            retryAttempts = 0;
                            logger.LogDebug("Done processing event {EventId}, checkpoint saved.", @event.Id);
                        }

                        // If we exit the foreach without cancellation, treat as completed
                        AddState(new CompletedState());
                        logger.LogDebug("Observation completed.");

                        return;
                    }
                    catch (TaskCanceledException)
                    {
                        AddState(new StoppedState());
                        logger.LogDebug("Processing events was stopped.");

                        return;
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Error while processing event {EventId}.", currentEventId);

                        var maxRetryAttemptsReached = retryAttempts == policy.MaxRetryAttempts;
                        if (maxRetryAttemptsReached)
                        {
                            logger.LogError(
                                "Stopping observer after configured max retry attempts of {MaxRetryAttempts} reached.",
                                policy.MaxRetryAttempts
                            );

                            AddState(new StoppedAfterRetryState());

                            break;
                        }

                        retryAttempts++;

                        var delayMs = Math.Min(
                            policy.InitialDelayInMs * Math.Pow(policy.BackOffFactor, retryAttempts - 1),
                            policy.MaxDelayInMs
                        );
                        var delay = TimeSpan.FromMilliseconds(delayMs);
                        var failedState = new FailedWillRetryState(
                            Exception: ex,
                            RetryCount: retryAttempts,
                            MaxRetryAttempts: policy.MaxRetryAttempts,
                            NextRetryDelayInMs: (int)delay.TotalMilliseconds
                        );
                        AddState(failedState);

                        logger.LogInformation(
                            "Reconnecting after error in {Delay}s (retry attempt {Attempt} of {MaxRetryAttempts})...",
                            delay.TotalSeconds,
                            retryAttempts,
                            policy.MaxRetryAttempts
                        );

                        try
                        {
                            await Task.Delay(delay, _cancellationTokenSource.Token).ConfigureAwait(false);
                        }
                        catch (TaskCanceledException)
                        {
                            logger.LogDebug("Reconnect cancelled.");
                            AddState(new StoppedState());

                            return;
                        }
                    }
                }
            }, _cancellationTokenSource.Token
        );
    }

    private async Task<Checkpoint> ProcessEvent(
        Event @event,
        CancellationToken cancellationToken
    )
    {
        using var scope = serviceProvider.CreateScope();
        var projectors = scope.ServiceProvider.GetServices<IProjector>().ToList();
        var checkpointStore = scope.ServiceProvider.GetRequiredService<ICheckpointStore>();

        var genericEvent = @event.ToGenericEvent();

        var totalProjectors = projectors.Count;
        var currentProjector = 0;

        foreach (var projector in projectors)
        {
            currentProjector++;
            var projectorTypeName = ProjectorTypeNameCache.GetDisplayName(projector.GetType());

            logger.LogInformation(
                "Projecting event {EventId} of type {EventType} with projector {ProjectorType} ({CurrentProjector}/{TotalProjectors})",
                @event.Id,
                @event.Type,
                projectorTypeName,
                currentProjector,
                totalProjectors
            );

            await projector.Project(genericEvent, cancellationToken).ConfigureAwait(false);
        }

        var checkpoint = new Checkpoint(@event.Id);

        await checkpointStore.StoreCheckpoint(checkpoint, cancellationToken).ConfigureAwait(false);

        return checkpoint;
    }

    public async Task Stop(CancellationToken cancellationToken)
    {
        if (_states.LastOrDefault() is not ObservingState)
        {
            return;
        }

        logger.LogDebug("Stopping event observation");

        await _cancellationTokenSource.CancelAsync().ConfigureAwait(false);

        if (_observerTask is not null)
        {
            try
            {
                await _observerTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Either the worker itself was cancelled or the caller's
                // cancellation token tripped — both are expected during shutdown.
            }
        }
    }
}
