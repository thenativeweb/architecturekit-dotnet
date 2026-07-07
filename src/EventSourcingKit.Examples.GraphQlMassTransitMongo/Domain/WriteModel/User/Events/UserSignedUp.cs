using System;
namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.WriteModel.User.Events;

[EventType("net.eventsourcingkit.tests.user-signed-up.v1")]
public record UserSignedUpEventV1(
    Guid Id,
    string Name,
    string Email
) : IEventData;

