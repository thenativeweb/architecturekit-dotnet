using Pulse.Examples.RestMediatrPostgres.Api.Books.Dtos;
using Pulse.Examples.RestMediatrPostgres.Domain.ReadModel.Projections;
using Pulse.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;

namespace Pulse.Examples.RestMediatrPostgres.Api.Books;

public static class BookExtensions
{
    public static BookDto ToDto(this Book book)
        => new(
            book.Id,
            book.Title,
            book.Author
        );
}

