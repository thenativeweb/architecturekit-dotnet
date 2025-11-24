using Pulse.Annotations;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Replaying;

/// <summary>
///   Contains a state together with the event that led to this state.
///   To be used on the writing (or command) side, it contains the whole event.
/// </summary>
public record StateChange<T>(
    Event Event,
    T State
) where T : IReplayable<T>, new();

public static class StateChangeExtensions
{
    public static StateChange<T> Apply<T>(
        this StateChange<T> stateChange,
        Event @event
    ) where T : IReplayable<T>, new()
    {
        if (@event.Id <= stateChange.Event.Id)
        {
            return stateChange;
        }

        var newState = stateChange.State.Apply(@event.Data);

        return new StateChange<T>(@event, newState);
    }
}
