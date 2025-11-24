namespace Pulse.Store;

public interface IEventConverter
{
        public Event Convert(
            EventSourcingDb.Types.Event @event,
            bool removeSubjectPrefix
        );
}
