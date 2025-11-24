using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pulse.Projecting;
using Pulse.Store;
        using var scope = serviceProvider.CreateScope();
        using var scope = serviceProvider.CreateScope();
        var projectors = serviceProvider.GetServices<IProjector>();
        var checkpointStore = scope.ServiceProvider.GetRequiredService<ICheckpointStore>();

        foreach (var projector in projectors)
        {
            await projector.Project(@event, cancellationToken);
        }

        var checkpoint = new Checkpoint(@event.Id);

        await checkpointStore.StoreCheckpoint(checkpoint, cancellationToken);
    }
}
