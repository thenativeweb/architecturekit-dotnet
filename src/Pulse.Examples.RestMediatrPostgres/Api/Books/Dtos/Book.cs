namespace Pulse.Examples.RestMediatrPostgres.Api.Books.Dtos;

public record BookDto(
    Guid Id,
    string Title,
    string Author
);

