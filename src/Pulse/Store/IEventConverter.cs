namespace Pulse.Store;

public interface IEventConverter
{
  Event Convert(
    EventSourcingDb.Types.Event evnt,
    bool removeSubjectPrefix
  );
}
