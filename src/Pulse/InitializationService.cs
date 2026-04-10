using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pulse.Observing;
using Pulse.Store;

namespace Pulse;

internal class InitializationService : BackgroundService
{
    private readonly ILogger<InitializationService> _logger;
    private readonly IEventStoreObserver _eventStoreObserver;
    private readonly IEventSchemaRegistrar _eventSchemaRegistrar;

    public InitializationService(
        ILogger<InitializationService> logger,
        IServiceProvider serviceProvider
    )
    {
        _logger = logger;

        using var scope = serviceProvider.CreateScope();

        _eventStoreObserver = scope.ServiceProvider.GetRequiredService<IEventStoreObserver>();
        _eventSchemaRegistrar = scope.ServiceProvider.GetRequiredService<IEventSchemaRegistrar>();
    }

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Initializing Pulse...");

        try
        {
            await _eventSchemaRegistrar.RegisterEventSchemasIfApplicable(cancellationToken).ConfigureAwait(false);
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
