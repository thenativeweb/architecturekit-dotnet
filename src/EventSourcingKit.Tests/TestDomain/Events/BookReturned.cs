using System;
namespace EventSourcingKit.Tests.TestDomain.Events;

[EventType("net.eventsourcingkit.tests.book-returned.v1")]
public record BookReturnedEventV1(
    Guid BookId,
    Guid UserId
) : IEventData;

