using Pulse.Annotations;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Replaying;

public static class ReplayableExtensions
{
    public static StateChange<T> GetInitialChange<T>(
        this IReplayable<T> replayable,
        Event @event
    ) where T : IReplayable<T>, new()
        => new(@event, replayable.Apply(@event.Data));
}
