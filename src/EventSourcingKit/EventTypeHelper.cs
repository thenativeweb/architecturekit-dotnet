using System;
using System.Reflection;

namespace EventSourcingKit;

public static class EventTypeHelper
{
    public static string GetTypeFor<T>()
        => typeof(T).GetCustomAttribute<EventTypeAttribute>()?.Value ??
           throw new InvalidOperationException(
               $"Event type attribute not found for type '{typeof(T).FullName}'. " +
               "Ensure the type has an [EventType] attribute."
           );

    public static string GetTypeFor(Type @event)
        => @event.GetCustomAttribute<EventTypeAttribute>()?.Value ??
           throw new InvalidOperationException(
               $"Event type attribute not found for type '{@event.FullName}'. " +
               "Ensure the type has an [EventType] attribute."
           );

    public static string GetTypeFor(object @event) => GetTypeFor(@event.GetType());
}
