using EventSourcingKit.Defaults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EventSourcingKit.Observing;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddDefaultCheckpointStore(this IServiceCollection services)
        => services.AddSingleton<ICheckpointStore, InMemoryCheckpointStore>();

    public static IServiceCollection AddCheckpointStore<T>(this IServiceCollection services)
        where T : class, ICheckpointStore
    {
        services.RemoveAll<ICheckpointStore>();

        services.AddScoped<ICheckpointStore, T>();

        return services;
    }
}
