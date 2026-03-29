namespace Pulse.Observing;

public abstract record ObserverState
{
    public DateTimeOffset SinceUtc { get; } = DateTimeOffset.UtcNow;
}

public record NotStartedYetState : ObserverState;

public record ObservingState : ObserverState;

public record StoppedState : ObserverState;

// This will never happen with the ESDB as the connection is kept alive indefinitely
public record CompletedState : ObserverState;

public record FailedAfterRetryState(
    Exception Exception
) : ObserverState;

public record FailedWillRetryState(
    Exception Exception,
    int RetryCount,
    int MaxRetryAttempts,
    int NextRetryDelayInMs
) : ObserverState;
