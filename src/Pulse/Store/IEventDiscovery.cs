namespace Pulse.Store;

public interface IEventDiscovery
{
  IReadOnlyDictionary<string, DiscoveredEvent> EventTypes { get; }
}
