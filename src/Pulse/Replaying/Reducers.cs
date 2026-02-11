namespace Pulse.Replaying;

public interface IReducer<TState, TId>;

public interface IUpdateReducer<TEvent, TState, TId> : IReducer<TState, TId>
    where TState : class where TEvent : class, IEventData
{
    public TState Update(Event<TEvent> @event, TState projection);
    public TId GetId(Event<TEvent> @event);
}

public interface ICreationReducer<TEvent, TState, TId> : IReducer<TState, TId>
    where TState : class where TEvent : class, IEventData
{
    public TState Create(Event<TEvent> @event);
}
