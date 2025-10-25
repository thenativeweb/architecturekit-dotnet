using Pulse.Annotations;

namespace Pulse.Tests.TestDomain.Events;

[EventType("de.pulse.tests.book-registered.v1")]
public record BookRegisteredEventV1(
  uint BookId,
  string Title,
  string Author
) : IEventData;
