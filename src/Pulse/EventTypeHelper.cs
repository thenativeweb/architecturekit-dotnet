using System.Reflection;
using Pulse.Annotations;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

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
