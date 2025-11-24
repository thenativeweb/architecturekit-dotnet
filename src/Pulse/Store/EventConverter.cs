using System.Globalization;
using Pulse.Annotations;

namespace Pulse.Store;

internal class EventConverter(
        IEventVerificationOptionsProvider eventVerificationOptionsProvider,
        IEventDiscovery eventDiscovery
) : IEventConverter
{
        public Event Convert(
            EventSourcingDb.Types.Event @event,
            bool removeSubjectPrefix
        )
        {
            var type =
                eventDiscovery.EventTypes.GetValueOrDefault(@event.Type)
                ?? throw new Exception($"Event data type '{@event.Type}' not found.");

            var eventData =
                @event.GetData(type.Type) as IEventData
                ?? throw new Exception($"Failed to deserialize event data of type '{@event.Type}'.");

            // EventSourcingDb guarantees Id is a valid uint
            var id = System.Convert.ToUInt32(@event.Id, CultureInfo.InvariantCulture);

            var subject = Subject.Parse(@event.Subject, removeSubjectPrefix);

            var eventIntegrity = new EventIntegrity
            {
                Hash = @event.Hash,
                Signature = @event.Signature
            };

            switch (eventVerificationOptionsProvider.Policy)
            {
                case EventVerificationPolicy.VerifyHashOnly:
                    @event.VerifyHash();
                    eventIntegrity = eventIntegrity with { HashVerified = true };
                    break;
                case EventVerificationPolicy.VerifySignature:
                    @event.VerifySignature(eventVerificationOptionsProvider.Key);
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
                Time = @event.Time,
                Source = @event.Source,
                Integrity = eventIntegrity,
                Type = @event.Type,
                Subject = subject
            };
        }
}
