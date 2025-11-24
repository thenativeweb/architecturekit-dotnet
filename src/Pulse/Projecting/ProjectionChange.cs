using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Pulse.Annotations;

namespace Pulse.Projecting;

/// <summary>
///   Contains a state together with the event that led to this state.
///   To be used on the reading (or query) side, the event does not contain the whole event data.
/// </summary>
public record ProjectionChange<T>(
    EventMetadata EventMetadata,
    T State
) where T : IReplayable<T>, new();

public static class ProjectionChangeExtensions
{
    public static ProjectionChange<T> Apply<T>(
        this ProjectionChange<T> stateChange,
        Event @event
    ) where T : IReplayable<T>, new()
    {
        if (@event.Id <= stateChange.EventMetadata.Id)
        {
            return stateChange;
        }

        var newState = stateChange.State.Apply(@event.Data);

        return new ProjectionChange<T>(@event, newState);
    }
}
