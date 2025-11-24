using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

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
