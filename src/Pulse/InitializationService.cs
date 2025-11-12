using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pulse.Observing;
using Pulse.Store;

namespace Pulse;

public class InitializationService(
  IServiceProvider serviceProvider
) : BackgroundService
{
  protected override async Task ExecuteAsync(CancellationToken cancellationToken)
  {
    using var scope = serviceProvider.CreateScope();

    var eventSchemaRegistrar = scope.ServiceProvider.GetRequiredService<IEventSchemaRegistrar>();
    var eventStoreObserver = scope.ServiceProvider.GetRequiredService<IEventStoreObserver>();

    await eventStoreObserver.Start(cancellationToken);
    await eventSchemaRegistrar.RegisterEventSchemasIfApplicable(cancellationToken);
  }
}
