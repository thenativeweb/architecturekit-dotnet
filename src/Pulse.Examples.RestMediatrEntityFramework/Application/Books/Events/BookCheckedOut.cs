using Pulse.Annotations;

namespace Pulse.Examples.RestMediatrEntityFramework.Application.Books.Events;

[EventType("de.pulse.tests.book-checked-out.v1")]
public record BookCheckedOutEventV1(
    Guid BookId,
    Guid UserId
) : IEventData;

