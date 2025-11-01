using Pulse.Annotations;

namespace Pulse.LibraryDomain.Events;

[EventType("de.pulse.tests.book-registered.v1")]
public record BookRegisteredEventV1(
  uint BookId,
  string Title,
  string Author
) : IEventData;
