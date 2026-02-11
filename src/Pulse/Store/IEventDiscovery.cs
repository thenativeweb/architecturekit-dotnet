namespace Pulse.Store;

internal interface IEventDiscovery
{
    public IReadOnlyDictionary<string, DiscoveredEvent> EventTypes { get; }
}

