using Microsoft.Extensions.DependencyInjection;
using Pulse.Defaults;

namespace Pulse.Observing;

public static class ServiceCollectionExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection WithDefaultCheckpointStore()
            => services.AddSingleton<ICheckpointStore, InMemoryCheckpointStore>();

        public IServiceCollection WithCheckpointStore<T>() where T : class, ICheckpointStore
            => services.AddScoped<ICheckpointStore, T>();
    }
}
