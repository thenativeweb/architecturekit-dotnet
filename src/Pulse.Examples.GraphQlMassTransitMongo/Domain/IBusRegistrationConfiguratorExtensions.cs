using MassTransit;
using Pulse.Examples.GraphQlMassTransitMongo.Domain.EventHandlers;
using Pulse.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Commands;
using Pulse.Examples.GraphQlMassTransitMongo.Shared;

namespace Pulse.Examples.GraphQlMassTransitMongo.Domain;

public static class IBusRegistrationConfiguratorExtensions
{
    public static void AddPresentation(
        this IBusRegistrationConfigurator configurator
    )
    {
        configurator.DisableUsageTelemetry();

        configurator.AddConsumer<RegisterBookCommandHandler>();
        configurator.AddConsumer<BookRegisteredEventHandler>();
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
