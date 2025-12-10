using Pulse.Annotations;

namespace Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Events;

[EventType("de.pulse.tests.book-registered.v1")]
public record BookRegisteredEventV1(
    Guid BookId,
    string Title,
    string Author
) : IEventData;

