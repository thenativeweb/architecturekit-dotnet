using System;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Events;
using EventSourcingKit.Projecting;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.ReadModel.Projections.Catalog;

public record Book : Projection<Guid>
{
    public string Title { get; init; } = null!;

    public string Author { get; init; } = null!;
}

public class BookRegisteredEventV1Reducer : ICreateReducer<Book, Guid, BookRegisteredEventV1>
{
    public Book Create(Event<BookRegisteredEventV1> @event)
        => new()
        {
            Id = @event.Data.BookId,
            Title = @event.Data.Title,
            Author = @event.Data.Author
        };
}
