using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Observing;

public abstract record ObserverState
{
    public DateTimeOffset SinceUtc { get; } = DateTimeOffset.UtcNow;
}

public record NotStartedYetState : ObserverState;
public record ObservingState : ObserverState;
public record CancelledState : ObserverState;

// This will never happen with the ESDB as the connection is kept alive indefinitely
public record CompletedState : ObserverState;
public record FailedState(
    Exception Exception
) : ObserverState;
