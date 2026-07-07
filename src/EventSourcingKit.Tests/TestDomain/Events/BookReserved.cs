using System;
namespace EventSourcingKit.Tests.TestDomain.Events;

[EventType("net.eventsourcingkit.tests.book-reserved.v1")]
public record BookReservedEventV1(
    Guid BookId,
    Guid UserId
) : IEventData;

