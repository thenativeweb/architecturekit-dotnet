using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Store;

public interface IEventSchemaRegistrar
{
    public Task RegisterEventSchemasIfApplicable(CancellationToken cancellationToken = default);
}
