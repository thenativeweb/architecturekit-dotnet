using MassTransit;

namespace Pulse.Examples.GraphQlMassTransitMongo.Application;

public static class ServiceCollectionExtensions
{
    public static void AddApplication(
        this IServiceCollection services
    )
    {
        services.AddMassTransit(c => { c.AddPresentation(); });
    }
}
