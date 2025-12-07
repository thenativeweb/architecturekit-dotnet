using Microsoft.Extensions.DependencyInjection;

namespace Pulse.Publishing;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddEventPublisher<T>(
        this IServiceCollection services
    ) where T : class, IEventPublisher
    {
        services.AddScoped<IEventPublisher, T>();

        return services;
    }
}

