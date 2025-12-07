namespace Pulse.Examples.RestMediatrEntityFramework.Presentation.Books.Dtos;

public record BookDto(
    Guid Id,
    string Title,
    string Author
);

