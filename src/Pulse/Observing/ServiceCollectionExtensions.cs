using Microsoft.Extensions.DependencyInjection;
using Pulse.Defaults;

namespace Pulse.Observing;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection WithDefaultCheckpointStore(
        this IServiceCollection services
    ) => services.AddSingleton<ICheckpointStore, InMemoryCheckpointStore>();

    public static IServiceCollection WithCheckpointStore<T>(
        this IServiceCollection services
    ) where T : class, ICheckpointStore
        => services.AddScoped<ICheckpointStore, T>();
}

