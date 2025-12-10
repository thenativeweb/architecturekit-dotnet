namespace Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Commands;

public record RegisterBookCommand(
    string Title,
    string Author
);

public record RegisterBookCommandResult(
    Guid BookId
);

