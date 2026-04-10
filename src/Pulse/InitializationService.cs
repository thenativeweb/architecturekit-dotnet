using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pulse.Observing;
using Pulse.Store;

namespace Pulse;

internal class InitializationService : BackgroundService
{
    private readonly ILogger<InitializationService> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly IEventStoreObserver _eventStoreObserver;

    public InitializationService(
        ILogger<InitializationService> logger,
        IServiceProvider serviceProvider
    )
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
        _eventStoreObserver = serviceProvider.GetRequiredService<IEventStoreObserver>();
    }

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Initializing Pulse...");

        try
        {
            using (var scope = _serviceProvider.CreateScope())
            {
                var eventSchemaRegistrar = scope.ServiceProvider.GetRequiredService<IEventSchemaRegistrar>();
                await eventSchemaRegistrar.RegisterEventSchemasIfApplicable(cancellationToken).ConfigureAwait(false);
            }

            await _eventStoreObserver.Start(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occured during initialization");
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Stopping Pulse...");

        await _eventStoreObserver.Stop(cancellationToken).ConfigureAwait(false);
    }
}
