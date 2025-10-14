namespace Pulse.Store;

public interface IEventDiscovery
{
  IReadOnlyDictionary<string, Type> EventTypes { get; }
}
