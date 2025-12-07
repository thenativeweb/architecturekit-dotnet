using Pulse.Annotations;

namespace Pulse.Tests.TestDomain.Events;

[EventType("de.pulse.tests.book-reserved.v1")]
public record BookReservedEventV1(
    Guid BookId,
    Guid UserId
) : IEventData;

