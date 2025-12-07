using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Annotations;

namespace Pulse.Projecting;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddCollectionProjection<T, TId, TDataStore, TInterface>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    ) where T : CollectionProjection<T, TId>, new()
        where TDataStore : class, ICollectionProjectionDataStore<T, TId>, TInterface
        where TInterface : class
    {
        var type = typeof(T);
        var idType = typeof(TId);

        var eventTypes = GetRelevantEventTypes(type);

        var projectorFactoryMethod = typeof(ProjectorFactory)
            .GetMethod(nameof(ProjectorFactory.GetCollectionProjector))!
            .MakeGenericMethod(type, idType);

        var projectorFactory =
            (IServiceProvider sp) => projectorFactoryMethod.Invoke(null, [sp, eventTypes]);

        services.AddScoped(typeof(IProjector), projectorFactory!);

        switch (lifetime)
        {
            case ServiceLifetime.Singleton:
                services.AddSingleton<TDataStore>();
                services.AddSingleton<TInterface>(sp => sp.GetRequiredService<TDataStore>());
                services.AddSingleton<ICollectionProjectionDataStore<T, TId>>(sp => sp.GetRequiredService<TDataStore>()
                );
                break;
            case ServiceLifetime.Scoped:
                services.AddScoped<TDataStore>();
                services.AddScoped<TInterface, TDataStore>();
                services.AddScoped<ICollectionProjectionDataStore<T, TId>, TDataStore>();
                break;
            case ServiceLifetime.Transient:
                services.AddTransient<TDataStore>();
                services.AddScoped<TInterface, TDataStore>();
                services.AddTransient<ICollectionProjectionDataStore<T, TId>, TDataStore>();
                break;
        }

        return services;
    }

    private static class ProjectorFactory
    {
        public static CollectionProjector<T, TId> GetCollectionProjector<T, TId>(
            IServiceProvider serviceProvider,
            IEnumerable<Type> eventTypes
        ) where T : CollectionProjection<T, TId>, new()
        {
            var genericType = typeof(ICollectionProjectionDataStore<,>).MakeGenericType(typeof(T), typeof(TId));
            var repository = (ICollectionProjectionDataStore<T, TId>)serviceProvider.GetRequiredService(genericType);

            // ToDo: It would be better to avoid creating a new instance here.
            var idSelector = (IdSelector<TId>)(@event => new T().GetId(@event));

            return new CollectionProjector<T, TId>(repository, eventTypes, idSelector);
        }

        public static InstanceProjector<T> GetInstanceProjector<T>(
            IServiceProvider serviceProvider,
            IEnumerable<Type> eventTypes
        ) where T : InstanceProjection<T>, new()
        {
            var genericType = typeof(IInstanceProjectionDataStore<>).MakeGenericType(typeof(T));
            var repository = (IInstanceProjectionDataStore<T>)serviceProvider.GetRequiredService(genericType);

            return new InstanceProjector<T>(repository, eventTypes);
        }
    }

    public static IServiceCollection AddInstanceProjection<T, TDataStore>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    ) where T : InstanceProjection<T>, new() where TDataStore : class, IInstanceProjectionDataStore<T>
    {
        var type = typeof(T);

        var eventTypes = GetRelevantEventTypes(type);

        var projectorFactoryMethod = typeof(ProjectorFactory)
            .GetMethod(nameof(ProjectorFactory.GetInstanceProjector))!
            .MakeGenericMethod(type);

        var projectorFactory =
            (IServiceProvider sp) => projectorFactoryMethod.Invoke(null, [sp, eventTypes]);

        services.AddScoped(typeof(IProjector), projectorFactory!);

        switch (lifetime)
        {
            case ServiceLifetime.Singleton:
                services.AddSingleton<TDataStore>();
                services.AddSingleton<IInstanceProjectionDataStore<T>>(sp => sp.GetRequiredService<TDataStore>());
                break;
            case ServiceLifetime.Scoped:
                services.AddScoped<TDataStore>();
                services.AddScoped<IInstanceProjectionDataStore<T>, TDataStore>();
                break;
            case ServiceLifetime.Transient:
                services.AddTransient<TDataStore>();
                services.AddTransient<IInstanceProjectionDataStore<T>, TDataStore>();
                break;
        }

        return services;
    }

    private static List<Type> GetRelevantEventTypes(Type type)
    {
        return
        [
            .. type
                .GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
                .SelectMany(m => m.GetParameters())
                .Where(p => typeof(IEventData).IsAssignableFrom(p.ParameterType))
                .Select(p => p.ParameterType)
                .Distinct()
        ];
    }
}

