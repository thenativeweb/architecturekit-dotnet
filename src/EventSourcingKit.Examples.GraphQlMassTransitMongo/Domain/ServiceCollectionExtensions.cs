using MassTransit;
using Microsoft.Extensions.DependencyInjection;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain;

public static class ServiceCollectionExtensions
{
    public static void AddApplication(
        this IServiceCollection services
    )
    {
        services.AddMassTransit(c => { c.AddPresentation(); });
    }
}
