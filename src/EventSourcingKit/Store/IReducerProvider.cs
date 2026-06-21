namespace EventSourcingKit.Store;

public interface IReducerProvider
{
    public Projecting.IReducer<T, TId, TEvent>? GetProjectionReducer<T, TId, TEvent>()
        where T : IUnique<TId> where TEvent : class, IEventData;

    public Replaying.IReducer<T, TId, TEvent>? GetStateReducer<T, TId, TEvent>()
        where T : IUnique<TId> where TEvent : class, IEventData;

    public Replaying.IReducer<TState, TEvent>? GetStateReducer<TState, TEvent>()
        where TEvent : class, IEventData;
}
