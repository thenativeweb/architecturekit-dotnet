using System;
namespace EventSourcingKit.Tests.TestDomain.Events;

[EventType("net.eventsourcingkit.tests.user-signed-up.v1")]
public record UserSignedUpEventV1(
    Guid UserId,
    string FullName,
    string Email
) : IEventData;

