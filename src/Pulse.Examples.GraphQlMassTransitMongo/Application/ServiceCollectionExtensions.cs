using System.Reflection;
using MassTransit;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.CommandHandlers;
using Pulse.Examples.GraphQlMassTransitMongo.Shared;

namespace Pulse.Examples.GraphQlMassTransitMongo.Application;

public static class ServiceCollectionExtensions
{
    public static void AddApplication(
        this IServiceCollection services
    )
    {
        services.AddMediator(cfg =>
        {
            cfg.AddConsumer<RegisterBookCommandHandler>();
        });

        services.AddMassTransit(x =>
        {
            x.AddConsumer<RegisterBookCommandHandler>();
            x.AddRequestClient<RegisterBookCommandHandler>();

            x.UsingInMemory((context, cfg) =>
            {
                cfg.UseConsumeFilter(typeof(LoggerFilter<>), context);
            });
        });
    }
}
