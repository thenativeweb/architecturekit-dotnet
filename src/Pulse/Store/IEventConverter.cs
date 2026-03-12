namespace Pulse.Store;

internal interface IEventConverter
{
    public Event Convert(
        EventSourcingDb.Types.Event @event,
        bool removeSubjectPrefix
    );
}

