using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Store;

public interface IEventDiscovery
{
    public IReadOnlyDictionary<string, DiscoveredEvent> EventTypes { get; }
}
