namespace Pulse;

public interface IReducer<T, TId>;

public interface ICreationReducer<TEvent, T, TId> : IReducer<T, TId>
    where T : class where TEvent : class, IEventData
{
    public T Create(Event<TEvent> @event);
}

public interface IUpdateReducer<TEvent, T, TId> : IReducer<T, TId>
    where T : class where TEvent : class, IEventData
{
    public T Update(Event<TEvent> @event, T state);
    public TId GetId(Event<TEvent> @event);
}

public interface IDeletionReducer<TEvent, T, TId> : IReducer<T, TId>
    where TEvent : class, IEventData
{
    public TId GetId(Event<TEvent> @event);
}
