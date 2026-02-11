namespace Pulse;

public interface IReducer<T, TId, TEvent>;

public interface ICreationReducer<T, TId, TEvent> : IReducer<T, TId, TEvent>
    where T : class where TEvent : class, IEventData
{
    public T Create(Event<TEvent> @event);
}

public interface IUpdateReducer<T, TId, TEvent> : IReducer<T, TId, TEvent>
    where T : class where TEvent : class, IEventData
{
    public T Update(T state, Event<TEvent> @event);
    public TId GetId(Event<TEvent> @event);
}

public interface IDeletionReducer<T, TId, TEvent> : IReducer<T, TId, TEvent>
    where TEvent : class, IEventData
{
    public TId GetId(Event<TEvent> @event);
}
