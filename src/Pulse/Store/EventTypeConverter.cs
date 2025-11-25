using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Store;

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
            IsPhantom: eventType.IsPhantom,
            Schema: eventType.Schema
        );
    }
}
