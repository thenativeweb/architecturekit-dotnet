using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;

namespace ArchitectureKit;

// Returns the event type of an event that is known only as an IEvent, such as one of a history or
// of the events a decision yields. The event type is a static member of IEvent<TSelf>, so it is
// read through the interface the type of the event implements, once per type.
internal static class EventTypes
{
    private static readonly MethodInfo _eventTypeOf =
        typeof(EventTypes).GetMethod(nameof(EventTypeOf), BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException($"The method '{nameof(EventTypeOf)}' is missing.");

    private static readonly ConcurrentDictionary<Type, string> _byType = new();

    public static string Of(IEvent @event) => _byType.GetOrAdd(@event.GetType(), Resolve);

    private static string Resolve(Type type)
    {
        var declaringTypes = type.GetInterfaces()
            .Where(implemented => implemented.IsGenericType && implemented.GetGenericTypeDefinition() == typeof(IEvent<>))
            .Select(implemented => implemented.GetGenericArguments()[0])
            .ToArray();

        // A class that derives from an event inherits its event type, and with it its interface,
        // which names the base class rather than the derived one.
        var declaringType = declaringTypes.Contains(type) ? type : declaringTypes.Length == 1 ? declaringTypes[0] : null;
        if (declaringType is null)
        {
            throw new PermanentException($"The type '{TypeNames.Of(type)}' declares no event type, since it does not implement IEvent<{TypeNames.Of(type)}>.");
        }

        var eventType = _eventTypeOf.MakeGenericMethod(declaringType).Invoke(null, null) as string
            ?? throw new PermanentException($"The type '{TypeNames.Of(declaringType)}' declares an event type that is null.");

        // An empty event type can never be written, so it is refused here rather than by the
        // database, as Rust refuses it when the event is compiled.
        if (eventType.Length == 0)
        {
            throw new PermanentException($"The type '{TypeNames.Of(declaringType)}' declares an event type that is empty.");
        }

        return eventType;
    }

    private static string EventTypeOf<TEvent>() where TEvent : IEvent<TEvent> => TEvent.EventType;
}
