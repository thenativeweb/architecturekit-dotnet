using System;
namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Events;

[EventType("net.eventsourcingkit.tests.book-checked-out.v1")]
public record BookCheckedOutEventV1(
    Guid BookId,
    Guid UserId
) : IEventData;

