using Microsoft.Extensions.DependencyInjection;

namespace Pulse.Store;

public class ReducerProvider(
    IServiceProvider serviceProvider
) : IReducerProvider
{
    public IReducer<T, TId, TEvent>? GetReducer<T, TId, TEvent>()
    {
        return serviceProvider.GetService<IReducer<T, TId, TEvent>>();
    }

    public IReducer<T, TEvent>? GetReducer<T, TEvent>()
    {
        return serviceProvider.GetService<IReducer<T, TEvent>>();
    }
}
