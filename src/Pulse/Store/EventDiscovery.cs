using Pulse.Annotations;

namespace Pulse.Store;

public class EventDiscovery : IEventDiscovery
{
  private static readonly Type EventDataType = typeof(IEventData);

  public IReadOnlyDictionary<string, Type> EventTypes { get; }

  public EventDiscovery()
  {
    EventTypes = AppDomain.CurrentDomain
      .GetAssemblies()
      .SelectMany(a => a.GetTypes())
      .Where(t => EventDataType.IsAssignableFrom(t) && t != EventDataType && t is { IsClass: true, IsAbstract: false })
      .ToDictionary(EventTypeHelper.GetTypeFor, t => t);
  }
}
