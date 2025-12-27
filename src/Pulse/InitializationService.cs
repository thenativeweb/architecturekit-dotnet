using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pulse.Observing;
using Pulse.Store;

namespace Pulse;

public class InitializationService(
    ILogger<InitializationService> logger,
    IServiceProvider serviceProvider
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Initializing Pulse...");

        try
        {
            using var scope = serviceProvider.CreateScope();

            var eventSchemaRegistrar = scope.ServiceProvider.GetRequiredService<IEventSchemaRegistrar>();
            var eventStoreObserver = scope.ServiceProvider.GetRequiredService<IEventStoreObserver>();

            await eventSchemaRegistrar.RegisterEventSchemasIfApplicable(cancellationToken);
            await eventStoreObserver.Start(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "An error occured during initialization");
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Stopping Pulse...");

        using var scope = serviceProvider.CreateScope();

        var eventStoreObserver = scope.ServiceProvider.GetRequiredService<IEventStoreObserver>();

        await eventStoreObserver.Stop(cancellationToken);
    }
}
