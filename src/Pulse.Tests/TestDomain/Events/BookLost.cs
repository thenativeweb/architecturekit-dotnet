namespace Pulse.Tests.TestDomain.Events;

[EventType("de.pulse.tests.book-lost.v1")]
public record BookLostEventV1 : IEventData;
