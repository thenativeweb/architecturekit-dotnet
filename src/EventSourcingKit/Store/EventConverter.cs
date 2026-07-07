using System;
using System.Collections.Generic;
using System.Globalization;

namespace EventSourcingKit.Store;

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
            ?? throw new InvalidOperationException(
                $"Event data type '{@event.Type}' not found in discovery. " +
                "Ensure all event types are registered via the [EventType] attribute."
            );

        var eventData =
            @event.GetData(type.Type) as IEventData
            ?? throw new InvalidOperationException(
                $"Failed to deserialize event data of type '{@event.Type}' to '{type.Type.FullName}'."
            );

        // EventSourcingDb guarantees Id is a valid uint
        var id = System.Convert.ToUInt32(@event.Id, CultureInfo.InvariantCulture);

        var subject = Subject.Parse(@event.Subject, removeSubjectPrefix);

        var convertedEvent = new Event
        {
            Data = eventData,
            Id = id,
            Time = @event.Time,
            Source = @event.Source,
            Signature = @event.Signature,
            Hash = @event.Hash,
            Type = @event.Type,
            Subject = subject
        };

        switch (eventVerificationOptionsProvider.Policy)
        {
            case EventVerificationPolicy.VerifyHashOnly:
                @event.VerifyHash();
                convertedEvent = convertedEvent with { IsHashVerified = true };
                break;
            case EventVerificationPolicy.VerifySignature:
                // The VerifySignature policy requires a configured public key, so Key is non-null here.
                @event.VerifySignature(eventVerificationOptionsProvider.Key!);
                convertedEvent = convertedEvent with { IsHashVerified = true, IsSignatureVerified = true };
                break;
            case EventVerificationPolicy.None:
                break;
        }

        return convertedEvent;
    }
}
