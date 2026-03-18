using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pulse.Defaults;

namespace Pulse.Observing;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddDefaultCheckpointStore(this IServiceCollection services)
        => services.AddScoped<ICheckpointStore, InMemoryCheckpointStore>();

    public static IServiceCollection AddCheckpointStore<T>(this IServiceCollection services)
        where T : class, ICheckpointStore
        => services.Replace(ServiceDescriptor.Scoped<ICheckpointStore, T>());
}
