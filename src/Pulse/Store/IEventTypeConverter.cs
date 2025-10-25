namespace Pulse.Store;

public interface IEventTypeConverter
{
  EventType Convert(
    EventSourcingDb.Types.EventType eventType
  );
}
