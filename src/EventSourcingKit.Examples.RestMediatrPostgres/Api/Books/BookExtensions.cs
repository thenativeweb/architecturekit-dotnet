using EventSourcingKit.Examples.RestMediatrPostgres.Api.Books.Dtos;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Api.Books;

public static class BookExtensions
{
    public static BookDto ToDto(this Book book)
        => new(
            book.Id,
            book.Title,
            book.Author,
            book.Status
        );
}

