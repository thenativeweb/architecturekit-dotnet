namespace Pulse.Store;

public interface IReducerProvider
{
    public IReducer<T, TId, TEvent>? GetReducer<T, TId, TEvent>();
    public IReducer<T, TEvent>? GetReducer<T, TEvent>();
}
