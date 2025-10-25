using System.Globalization;
using Pulse.Annotations;

namespace Pulse.Store;

internal class EventConverter(
  IEventVerificationOptionsProvider eventVerificationOptionsProvider,
  IEventDiscovery eventDiscovery
) : IEventConverter
{
  public Event Convert(
    EventSourcingDb.Types.Event evnt,
    bool removeSubjectPrefix
  )
  {
    var type =
      eventDiscovery.EventTypes.GetValueOrDefault(evnt.Type)
      ?? throw new Exception($"Event data type '{evnt.Type}' not found");

    var eventData =
      evnt.GetData(type.Type) as IEventData
      ?? throw new Exception($"Failed to deserialize event data of type '{evnt.Type}'");

    // EventSourcingDb guarantees Id is a valid uint
    var id = System.Convert.ToUInt32(evnt.Id, CultureInfo.InvariantCulture);

    var subject = Subject.Parse(evnt.Subject, removeSubjectPrefix);

    var eventIntegrity = new EventIntegrity
    {
      Hash = evnt.Hash,
      Signature = evnt.Signature
    };

    switch (eventVerificationOptionsProvider.Policy)
    {
      case EventVerificationPolicy.VerifyHashOnly:
        evnt.VerifyHash();
        eventIntegrity = eventIntegrity with { HashVerified = true };
        break;
      case EventVerificationPolicy.VerifySignature:
        evnt.VerifySignature(eventVerificationOptionsProvider.Key);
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
