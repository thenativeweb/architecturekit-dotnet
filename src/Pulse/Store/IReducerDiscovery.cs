namespace Pulse.Store;

public interface IReducerDiscovery
{
    public IReducer<T, TId> GetReducer<T, TId, TEvent>();
    public IReducer<T, TId> GetReducer<T, TId>(Type eventType);
}
