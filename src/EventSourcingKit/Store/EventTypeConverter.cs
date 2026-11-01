using System.Collections.Generic;
namespace EventSourcingKit.Store;

internal class EventTypeConverter(
    IEventDiscovery eventDiscovery
) : IEventTypeConverter
{
    public EventType Convert(
        EventSourcingDb.Types.EventType eventType
    )
    {
        return new EventType(
            Type: eventType.Type,
            EventDataType: eventDiscovery.EventTypes.GetValueOrDefault(eventType.Type)?.Type,
            // The client SDK tells whether a type has events; EventSourcingKit keeps
            // calling a type without any a phantom, so its own API stays as it is.
            IsPhantom: !eventType.HasEvents,
            Schema: eventType.Schema
        );
    }
}

