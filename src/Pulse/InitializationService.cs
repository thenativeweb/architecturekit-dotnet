using Microsoft.Extensions.Hosting;
using Pulse.Observing;
using Pulse.Store;

namespace Pulse;

public class InitializationService(
        IEventStoreObserver eventStoreObserver,
        IEventSchemaRegistrar eventSchemaRegistrar
) : BackgroundService
{
        protected override async Task ExecuteAsync(CancellationToken cancellationToken)
        {
            await eventStoreObserver.Start(cancellationToken);
            await eventSchemaRegistrar.RegisterEventSchemasIfApplicable(cancellationToken);
        }
}
