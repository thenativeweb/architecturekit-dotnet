namespace Pulse.Replaying;

public interface IReducer<TState, TId, TEvent> where TState : IUnique<TId> where TEvent : class, IEventData;

public interface IReducer<TState, TEvent> where TEvent : class, IEventData;

/// <summary>
///     Creates a new state, typically used to project events starting a unique subject.
/// </summary>
public interface ICreatingReducer<TState, TId, TEvent> : IReducer<TState, TId, TEvent>
    where TState : IUnique<TId> where TEvent : class, IEventData
{
    public TState Create(Event<TEvent> @event);
}

/// <summary>
///     Updates an existing state representing a unique subject.
/// </summary>
public interface IUpdatingReducer<TState, TId, TEvent> : IReducer<TState, TId, TEvent>
    where TState : IUnique<TId> where TEvent : class, IEventData
{
    public TState Apply(TState projection, Event<TEvent> @event);
}

/// <summary>
///     Creates a new state if not existing, otherwise updates an existing one.
///     This is used for cross-subject state.
/// </summary>
public interface IUpsertReducer<TState, TEvent> : IReducer<TState, TEvent>
    where TEvent : class, IEventData
{
    public TState Apply(TState? projection, Event<TEvent> @event);
}
