namespace Pulse.Store;

public interface IEventDiscovery
{
    public IReadOnlyDictionary<string, DiscoveredEvent> EventTypes { get; }
}

