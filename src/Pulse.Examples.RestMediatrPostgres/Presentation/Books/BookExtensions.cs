using Pulse.Examples.RestMediatrPostgres.Application.Books.Projections;
using Pulse.Examples.RestMediatrPostgres.Presentation.Books.Dtos;

namespace Pulse.Examples.RestMediatrPostgres.Presentation.Books;

public static class BookExtensions
{
    public static BookDto ToDto(this Book book)
        => new(
            book.Id,
            book.Title,
            book.Author
        );
}

