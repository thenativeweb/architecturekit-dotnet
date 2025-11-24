using Microsoft.Extensions.Hosting;
using Pulse.Observing;
using Pulse.Store;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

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
