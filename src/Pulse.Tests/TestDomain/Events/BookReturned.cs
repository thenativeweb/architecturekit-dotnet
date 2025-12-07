using Pulse.Annotations;

namespace Pulse.Tests.TestDomain.Events;

[EventType("de.pulse.tests.book-returned.v1")]
public record BookReturnedEventV1(
    Guid BookId,
    Guid UserId
) : IEventData;

