using System;
namespace EventSourcingKit.Examples.RestMediatrPostgres.Domain.WriteModel.Users.Events;

[EventType("net.eventsourcingkit.tests.user-signed-up.v1")]
public record UserSignedUpEventV1(
    Guid Id,
    string Name,
    string Email
) : IEventData;

