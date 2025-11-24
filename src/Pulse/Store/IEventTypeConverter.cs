namespace Pulse.Store;

public interface IEventTypeConverter
{
        public EventType Convert(
            EventSourcingDb.Types.EventType eventType
        );
}
