using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Annotations;

namespace Pulse.Projecting;

public static class ServiceCollectionExtensions
{
        public static IServiceCollection AddCollectionProjection<T, TId, TDataStore>(
            this IServiceCollection services,
            ServiceLifetime lifetime = ServiceLifetime.Scoped
        ) where T : ICollectionProjection<T, TId>, new() where TDataStore : class, ICollectionProjectionDataStore<T, TId>
        {
            var type = typeof(T);
            var idType = typeof(TId);

            var eventTypes = GetRelevantEventTypes<T>(type);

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
                    services.AddSingleton<ICollectionProjectionDataStore<T, TId>>(sp => sp.GetRequiredService<TDataStore>());
                    break;
                case ServiceLifetime.Scoped:
                    services.AddScoped<TDataStore>();
                    services.AddScoped<ICollectionProjectionDataStore<T, TId>, TDataStore>();
                    break;
                case ServiceLifetime.Transient:
                    services.AddTransient<TDataStore>();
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
            ) where T : ICollectionProjection<T, TId>, new()
            {
                var genericType = typeof(ICollectionProjectionDataStore<,>).MakeGenericType(typeof(T), typeof(TId));
                var repository = (ICollectionProjectionDataStore<T, TId>)serviceProvider.GetRequiredService(genericType);

                var getIdMethod = typeof(T).GetMethod(nameof(T.GetId), BindingFlags.Public | BindingFlags.Static);

                var idSelector = (IdSelector<TId>)Delegate.CreateDelegate(typeof(IdSelector<TId>), getIdMethod!);

                return new CollectionProjector<T, TId>(repository, eventTypes, idSelector);
            }

            public static InstanceProjector<T> GetInstanceProjector<T>(
                IServiceProvider serviceProvider,
                IEnumerable<Type> eventTypes
            ) where T : IInstanceProjection<T>, new()
            {
                var genericType = typeof(IInstanceProjectionDataStore<>).MakeGenericType(typeof(T));
                var repository = (IInstanceProjectionDataStore<T>)serviceProvider.GetRequiredService(genericType);

                return new InstanceProjector<T>(repository, eventTypes);
            }
        }

        public static IServiceCollection AddInstanceProjection<T, TDataStore>(
            this IServiceCollection services,
            ServiceLifetime lifetime = ServiceLifetime.Scoped
        ) where T : IInstanceProjection<T>, new() where TDataStore : class, IInstanceProjectionDataStore<T>
        {
            var type = typeof(T);

            var eventTypes = GetRelevantEventTypes<T>(type);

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

        private static List<Type> GetRelevantEventTypes<T>(Type type)
        {
            return [.. type
                .GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
                .SelectMany(m => m.GetParameters())
                .Where(p => typeof(IEventData).IsAssignableFrom(p.ParameterType))
                .Select(p => p.ParameterType)
                .Distinct()];
        }
}
