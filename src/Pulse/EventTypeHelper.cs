using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Pulse.Annotations;

namespace Pulse;

internal static class EventTypeHelper
{
    public static string GetTypeFor<T>()
        => typeof(T).GetCustomAttribute<EventTypeAttribute>()?.Value ??
              throw new Exception("Event type attribute not found.");

    public static string GetTypeFor(Type @event)
        => @event.GetCustomAttribute<EventTypeAttribute>()?.Value ??
              throw new Exception("Event type attribute not found.");

    public static string GetTypeFor(object @event) => GetTypeFor(@event.GetType());
}
