using System.Globalization;

namespace Pulse.Store;

public class EventConverter : IEventConverter
{
  private readonly IEventVerificationOptionsProvider _eventVerificationOptionsProvider;
  private static readonly Type EventDataType = typeof(IEventData);
  private readonly Dictionary<string, Type> _eventDataTypes;

  public EventConverter(IEventVerificationOptionsProvider eventVerificationOptionsProvider)
  {
    _eventVerificationOptionsProvider = eventVerificationOptionsProvider;
    _eventDataTypes = AppDomain.CurrentDomain
      .GetAssemblies()
      .SelectMany(a => a.GetTypes())
      .Where(t => EventDataType.IsAssignableFrom(t) && t != EventDataType && t is { IsClass: true, IsAbstract: false })
      .ToDictionary(EventType.Of, t => t);
  }

  public Event Convert(
    EventSourcingDb.Types.Event evnt,
    bool removeSubjectPrefix
  )
  {
    var type =
      _eventDataTypes.GetValueOrDefault(evnt.Type)
      ?? throw new Exception($"Event data type '{evnt.Type}' not found");

    var eventData =
      evnt.GetData(type) as IEventData
      ?? throw new Exception($"Failed to deserialize event data of type '{evnt.Type}'");

    // EventSourcingDb guarantees Id is a valid uint
    var id = System.Convert.ToUInt32(evnt.Id, CultureInfo.InvariantCulture);

    var subject = Subject.Parse(evnt.Subject, removeSubjectPrefix);

    var eventIntegrity = new EventIntegrity
    {
      Hash = evnt.Hash,
      Signature = evnt.Signature
    };

    switch (_eventVerificationOptionsProvider.Policy)
    {
      case EventVerificationPolicy.VerifyHashOnly:
        evnt.VerifyHash();
        eventIntegrity = eventIntegrity with { HashVerified = true };
        break;
      case EventVerificationPolicy.VerifySignature:
        evnt.VerifySignature(_eventVerificationOptionsProvider.Key);
        eventIntegrity = eventIntegrity with
        {
          HashVerified = true,
          SignatureVerified = true
        };
        break;
      case EventVerificationPolicy.None:
        break;
    }

    return new Event
    {
      Data = eventData,
      Id = id,
      Time = evnt.Time,
      Source = evnt.Source,
      Integrity = eventIntegrity,
      Type = evnt.Type,
      Subject = subject
    };
  }
}
