using Microsoft.Extensions.DependencyInjection;

namespace Pulse.Projecting;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddProjection<TProjection, TId, TDataStore>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    ) where TProjection : Projection<TId>
        where TDataStore : class, IProjectionDataStore<TProjection, TId>
    {
        switch (lifetime)
        {
            case ServiceLifetime.Singleton:
                services.AddSingleton<TDataStore>();
                services.AddSingleton<IProjectionDataStore<TProjection, TId>>(sp => sp.GetRequiredService<TDataStore>());
                break;
            case ServiceLifetime.Scoped:
                services.AddScoped<TDataStore>();
                services.AddScoped<IProjectionDataStore<TProjection, TId>, TDataStore>();
                break;
            case ServiceLifetime.Transient:
                services.AddTransient<TDataStore>();
                services.AddTransient<IProjectionDataStore<TProjection, TId>, TDataStore>();
                break;
        }

        services.AddTransient<IProjector, Projector<TProjection, TId>>();

        return services;
    }

    public static IServiceCollection AddProjection<TProjection, TId, TDataStore, TInterface>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    ) where TProjection : Projection<TId>
        where TDataStore : class, IProjectionDataStore<TProjection, TId>, TInterface
        where TInterface : class
    {
        switch (lifetime)
        {
            case ServiceLifetime.Singleton:
                services.AddSingleton<TDataStore>();
                services.AddSingleton<TInterface>(sp => sp.GetRequiredService<TDataStore>());
                services.AddSingleton<IProjectionDataStore<TProjection, TId>>(sp => sp.GetRequiredService<TDataStore>());
                break;
            case ServiceLifetime.Scoped:
                services.AddScoped<TDataStore>();
                services.AddScoped<TInterface, TDataStore>();
                services.AddScoped<IProjectionDataStore<TProjection, TId>, TDataStore>();
                break;
            case ServiceLifetime.Transient:
                services.AddTransient<TDataStore>();
                services.AddTransient<TInterface, TDataStore>();
                services.AddTransient<IProjectionDataStore<TProjection, TId>, TDataStore>();
                break;
        }

        services.AddTransient<IProjector, Projector<TProjection, TId>>();

        return services;
    }

    public static IServiceCollection AddProjector<TProjector>(
        this IServiceCollection services,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    ) where TProjector : class, IProjector
    {
        switch (lifetime)
        {
            case ServiceLifetime.Singleton:
                services.AddSingleton<TProjector>();
                services.AddSingleton<IProjector>(sp => sp.GetRequiredService<TProjector>());
                break;
            case ServiceLifetime.Scoped:
                services.AddScoped<IProjector, TProjector>();
                services.AddScoped<TProjector, TProjector>();
                break;
            case ServiceLifetime.Transient:
                services.AddTransient<IProjector, TProjector>();
                services.AddTransient<TProjector, TProjector>();
                break;
        }

        return services;
    }
}
