namespace EventSourcingKit.Store;

internal interface IEventTypeConverter
{
    public EventType Convert(
        EventSourcingDb.Types.EventType eventType
    );
}

