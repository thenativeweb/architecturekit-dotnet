namespace Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Commands;

public record CheckOutBookCommand(
    Guid BookId,
    Guid UserId
);

