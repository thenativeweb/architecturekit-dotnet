using System;
namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Events;

[EventType("net.eventsourcingkit.tests.book-registered.v1")]
public record BookRegisteredEventV1(
    Guid BookId,
    string Title,
    string Author
) : IEventData;

