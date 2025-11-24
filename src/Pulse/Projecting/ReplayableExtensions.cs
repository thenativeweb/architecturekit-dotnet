using Pulse.Annotations;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Projecting;

public static class ReplayableExtensions
{
    public static ProjectionChange<T> GetInitialProjectionChange<T>(
        this IReplayable<T> replayable,
        Event @event
    ) where T : IReplayable<T>, new()
        => new(@event, replayable.Apply(@event.Data));
}
