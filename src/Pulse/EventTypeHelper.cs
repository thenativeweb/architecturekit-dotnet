using System.Reflection;
using Pulse.Annotations;

namespace Pulse;

internal static class EventTypeHelper
{
  public static string GetTypeFor<T>()
    => typeof(T).GetCustomAttribute<EventTypeAttribute>()?.Value ??
       throw new Exception("Event type attribute not found");

  public static string GetTypeFor(Type evnt)
    => evnt.GetCustomAttribute<EventTypeAttribute>()?.Value ??
       throw new Exception("Event type attribute not found");

  public static string GetTypeFor(object evnt) => GetTypeFor(evnt.GetType());
}
