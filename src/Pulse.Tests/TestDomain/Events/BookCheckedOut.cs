using Pulse.Annotations;

namespace Pulse.Tests.TestDomain.Events;

[EventType("de.pulse.tests.book-checked-out.v1")]
public record BookCheckedOutEventV1(
    Guid BookId,
    Guid UserId
) : IEventData;

