using Pulse.Projecting;

namespace Pulse;

public interface IReducer<T, TEvent>;

public interface IUpsertReducer<T, TEvent> : IReducer<T, TEvent>
    where TEvent : class, IEventData
{
    public T Upsert(T? state, Event<TEvent> @event);
}

public interface IReducer<T, TId, TEvent>;

public interface ICreationReducer<T, TId, TEvent> : IReducer<T, TId, TEvent>
    where T : IUnique<TId> where TEvent : class, IEventData
{
    public T Create(Event<TEvent> @event);
}

public interface IUpdateReducer<T, TId, TEvent> : IReducer<T, TId, TEvent>
    where T : IUnique<TId> where TEvent : class, IEventData
{
    public T Update(T state, Event<TEvent> @event);
    public TId GetId(Event<TEvent> @event);
}

public interface IDeletionReducer<T, TId, TEvent> : IReducer<T, TId, TEvent>
    where T : Projection<TId> where TEvent : class, IEventData
{
    public TId GetId(Event<TEvent> @event);
}
