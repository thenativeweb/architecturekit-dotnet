namespace EventSourcingKit.Replaying;

public interface IReducer<TState, TId, TEvent> where TState : IUnique<TId> where TEvent : class, IEventData;

public interface IReducer<TState, TEvent> where TEvent : class, IEventData;

/// <summary>
///     Creates a new state, typically used to project events starting a unique subject.
/// </summary>
public interface ICreateReducer<TState, TId, TEvent> : IReducer<TState, TId, TEvent>
    where TState : IUnique<TId> where TEvent : class, IEventData
{
    public TState Create(Event<TEvent> @event);
}

/// <summary>
///     Updates an existing state representing a unique subject.
/// </summary>
public interface IUpdateReducer<TState, TId, TEvent> : IReducer<TState, TId, TEvent>
    where TState : IUnique<TId> where TEvent : class, IEventData
{
    public TState Apply(TState state, Event<TEvent> @event);
}

/// <summary>
///     Creates a new state if not existing, otherwise updates an existing one.
///     This is used for cross-subject state.
/// </summary>
public interface IUpsertReducer<TState, TEvent> : IReducer<TState, TEvent>
    where TEvent : class, IEventData
{
    public TState Apply(TState? state, Event<TEvent> @event);
}

