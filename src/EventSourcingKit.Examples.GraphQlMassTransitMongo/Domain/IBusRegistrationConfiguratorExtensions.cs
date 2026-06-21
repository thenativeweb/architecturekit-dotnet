using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Commands;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Shared;
using MassTransit;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain;

public static class IBusRegistrationConfiguratorExtensions
{
    public static void AddPresentation(
        this IBusRegistrationConfigurator configurator
    )
    {
        configurator.DisableUsageTelemetry();

        configurator.AddConsumer<RegisterBookCommandHandler>();
        configurator.AddRequestClient<RegisterBookCommand>();

        configurator.AddDelayedMessageScheduler();

        configurator.UsingInMemory((context, cfg) =>
            {
                cfg.UseDelayedMessageScheduler();
                cfg.UseConsumeFilter(typeof(LoggerFilter<>), context);
                cfg.ConfigureEndpoints(context);
            }
        );
    }
}
