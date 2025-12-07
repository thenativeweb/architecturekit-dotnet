using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Projections;
using Pulse.Examples.RestMediatrEntityFramework.Presentation.Books.Dtos;

namespace Pulse.Examples.RestMediatrEntityFramework.Presentation.Books;

public static class BookExtensions
{
    public static BookDto ToDto(this Book book)
        => new(
            book.Id,
            book.Title,
            book.Author
        );
}

