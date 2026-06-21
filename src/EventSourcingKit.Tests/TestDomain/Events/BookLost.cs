namespace EventSourcingKit.Tests.TestDomain.Events;

[EventType("net.eventsourcingkit.tests.book-lost.v1")]
public record BookLostEventV1 : IEventData;
