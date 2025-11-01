using Pulse.Annotations;

namespace Pulse.LibraryDomain.Events;

[EventType("de.pulse.tests.book-checked-out.v1")]
public record BookCheckedOutEventV1(
  uint BookId,
  Guid UserId
) : IEventData;
