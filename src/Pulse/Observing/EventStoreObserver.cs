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
    IServiceProvider serviceProvider,
    ObservationRetryPolicy policy
) : IEventStoreObserver
{
    private readonly List<ObserverState> _states = [new NotStartedYetState()];
    private readonly object _statesLock = new();

    public IReadOnlyCollection<ObserverState> States
    {
        get
        {
            lock (_statesLock)
            {
                return _states.ToArray();
            }
        }
    }

    public event Action<ObserverState>? StateChanged;

    private void AddState(ObserverState state)
    {
        lock (_statesLock)
        {
            _states.Add(state);
        }
        StateChanged?.Invoke(state);
    }

    private TaskCompletionSource<Exception?>? _taskCompletionSource;

    public Task Completion =>
        _taskCompletionSource?.Task ??
        throw new InvalidOperationException("Observer has not been started yet.");

    private readonly CancellationTokenSource _cancellationTokenSource = new();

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

        ObserveEventStoreWithReconnect(eventStore, checkpoint, cancellationToken);
    }

    private void ObserveEventStoreWithReconnect(
        IEventStore eventStore,
        Checkpoint initialCheckpoint,
        CancellationToken cancellationToken
    )
    {
        AddState(new ObservingState());
        _taskCompletionSource =
            new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);

        Task.Run(
            async () =>
            {
                var checkpoint = initialCheckpoint;
                var subject = new Subject("/");
                var retryAttempts = 0;
                var isCancellationRequested =
                    _cancellationTokenSource.IsCancellationRequested || cancellationToken.IsCancellationRequested;

                while (!isCancellationRequested)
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

                        await foreach (var @event in events.WithCancellation(_cancellationTokenSource.Token))
                        {
                            logger.LogDebug("Start processing event {EventId}.", @event.Id);
                            currentEventId = @event.Id;
                            checkpoint = await ProcessEvent(@event, _cancellationTokenSource.Token);
                            if (retryAttempts > 0)
                            {
                                AddState(new ObservingState());
                            }
                            retryAttempts = 0;
                            logger.LogDebug("Done processing event {EventId}, checkpoint saved.", @event.Id);
                        }

                        if (isCancellationRequested)
                        {
                            AddState(new StoppedState());
                            _taskCompletionSource.TrySetCanceled(cancellationToken);
                            logger.LogDebug("Observation cancelled.");

                            return;
                        }

                        // If we exit the foreach without cancellation, treat as completed
                        AddState(new CompletedState());
                        _taskCompletionSource.TrySetResult(null);
                        logger.LogDebug("Observation completed.");

                        return;
                    }
                    catch (TaskCanceledException)
                    {
                        AddState(new StoppedState());
                        _taskCompletionSource.TrySetCanceled(cancellationToken);
                        logger.LogDebug("Processing events was stopped.");

                        return;
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(
                            "Error while processing event {EventId}: {Message}. {StackTrace}",
                            currentEventId,
                            ex.Message,
                            ex.StackTrace
                        );

                        var maxRetryAttemptsReached = retryAttempts == policy.MaxRetryAttempts;
                        if (maxRetryAttemptsReached)
                        {
                            AddState(new StoppedAfterRetryState());
                            _taskCompletionSource.TrySetException(ex);

                            logger.LogError(
                                "Stopping observer after configured max retry attempts of {MaxRetryAttempts} reached.",
                                policy.MaxRetryAttempts
                            );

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
                            await Task.Delay(delay, _cancellationTokenSource.Token);
                        }
                        catch (TaskCanceledException)
                        {
                            logger.LogDebug("Reconnect cancelled.");
                            AddState(new StoppedState());
                            _taskCompletionSource.TrySetCanceled(cancellationToken);

                            return;
                        }
                    }

                    isCancellationRequested = _cancellationTokenSource.IsCancellationRequested ||
                                              cancellationToken.IsCancellationRequested;
                }
            }, cancellationToken
        );
    }

    private async Task<Checkpoint> ProcessEvent(
        Event @event,
        CancellationToken cancellationToken
    )
    {
        using var scope = serviceProvider.CreateScope();
        var projectors = scope.ServiceProvider.GetServices<IProjector>().ToList();
        var publisher = scope.ServiceProvider.GetService<IEventPublisher>();
        var checkpointStore = scope.ServiceProvider.GetRequiredService<ICheckpointStore>();

        var genericEvent = @event.ToGenericEvent();

        var totalProjectors = projectors.Count;
        var currentProjector = 0;

        foreach (var projector in projectors)
        {
            currentProjector++;
            var projectorType = projector.GetType();
            var projectorTypeName = projectorType.IsGenericType
                ? $"{projectorType.GetGenericTypeDefinition().FullName}<{string.Join(", ", projectorType.GetGenericArguments().Select(t => t.FullName))}>"
                : projectorType.FullName;

            logger.LogInformation(
                "Projecting event {EventId} of type {EventType} with projector {ProjectorType} ({CurrentProjector}/{TotalProjectors})",
                @event.Id,
                @event.Type,
                projectorTypeName,
                currentProjector,
                totalProjectors
            );

            await projector.Project(genericEvent, cancellationToken);
        }

        // ToDo: Deal with exceptions? At least once at most once delivery semantics?
        if (publisher is not null)
        {
            await publisher.PublishAsync(genericEvent, cancellationToken);
        }

        var checkpoint = new Checkpoint(@event.Id);

        await checkpointStore.StoreCheckpoint(checkpoint, cancellationToken);

        return checkpoint;
    }

    public async Task Stop(CancellationToken cancellationToken)
    {
        if (_states.Last() is not ObservingState)
        {
            return;
        }

        logger.LogDebug("Stopping event observation");

        await _cancellationTokenSource.CancelAsync();

        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
    }
}
