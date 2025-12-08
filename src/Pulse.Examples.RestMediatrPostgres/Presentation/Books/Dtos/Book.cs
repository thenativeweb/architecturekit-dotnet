namespace Pulse.Examples.RestMediatrPostgres.Presentation.Books.Dtos;

public record BookDto(
    Guid Id,
    string Title,
    string Author
);

