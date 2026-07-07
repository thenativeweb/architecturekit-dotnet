using System.Collections.Generic;
namespace EventSourcingKit.Store;

internal interface IEventDiscovery
{
    public IReadOnlyDictionary<string, DiscoveredEvent> EventTypes { get; }
}

