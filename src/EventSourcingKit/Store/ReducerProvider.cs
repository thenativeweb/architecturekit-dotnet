using System;
using Microsoft.Extensions.DependencyInjection;

namespace EventSourcingKit.Store;

public class ReducerProvider(
    IServiceProvider serviceProvider
) : IReducerProvider
{
    public Projecting.IReducer<T, TId, TEvent>? GetProjectionReducer<T, TId, TEvent>()
        where T : IUnique<TId> where TEvent : class, IEventData
    {
        return serviceProvider.GetService<Projecting.IReducer<T, TId, TEvent>>();
    }

    public Replaying.IReducer<T, TId, TEvent>? GetStateReducer<T, TId, TEvent>()
        where T : IUnique<TId> where TEvent : class, IEventData
    {
        return serviceProvider.GetService<Replaying.IReducer<T, TId, TEvent>>();
    }

    public Replaying.IReducer<T, TEvent>? GetStateReducer<T, TEvent>() where TEvent : class, IEventData
    {
        return serviceProvider.GetService<Replaying.IReducer<T, TEvent>>();
    }
}
