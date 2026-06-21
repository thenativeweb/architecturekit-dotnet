namespace EventSourcingKit.Replaying;

/// <summary>
///   Contains a state together with the event that led to this state.
///   To be used on the writing (or command) side, it contains the whole event.
/// </summary>
public record StateChange<TState>(
    Event Event,
    TState State
);
