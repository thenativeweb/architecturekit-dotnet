using System;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.WriteModel.Books.Events;
using EventSourcingKit.Projecting;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;

public record Book : Projection<Guid>
{
    public string Title { get; init; } = null!;
    public string Author { get; init; } = null!;
    public BookStatus Status { get; init; }
}

public class BookRegisteredEventV1Reducer : ICreateReducer<Book, Guid, BookRegisteredEventV1>
{
    public Book Create(Event<BookRegisteredEventV1> @event)
        => new()
        {
            Id = @event.Data.BookId,
            Title = @event.Data.Title,
            Author = @event.Data.Author,
            Status = BookStatus.Available
        };
}

public class BookCheckedOutEventV1Reducer : IUpdateReducer<Book, Guid, BookCheckedOutEventV1>
{
    public Guid GetId(Event<BookCheckedOutEventV1> @event) => @event.Data.BookId;

    public Book Apply(Book projection, Event<BookCheckedOutEventV1> _)
        => projection with { Status = BookStatus.CheckedOut };
}
