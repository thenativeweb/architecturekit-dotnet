using Pulse.Annotations;

namespace Pulse.LibraryDomain.Events;

[EventType("de.pulse.tests.book-reserved.v1")]
public record BookReservedEventV1(
  uint BookId,
  Guid UserId
) : IEventData;
