using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Observing;

public interface IEventStoreObserver
{
    public Task Start(CancellationToken cancellationToken);
}
