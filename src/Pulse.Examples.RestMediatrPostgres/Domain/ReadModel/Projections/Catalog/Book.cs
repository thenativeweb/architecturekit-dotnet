using Pulse.Examples.RestMediatrPostgres.Domain.WriteModel.Books.Events;
using Pulse.Projecting;

namespace Pulse.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;

public record Book : Projection<Guid>
{
    public string Title { get; init; } = null!;

    public string Author { get; init; } = null!;
}

public class BookRegisteredEventV1Reducer : ICreationReducer<BookRegisteredEventV1, Book, Guid>
{
    public Book Create(Event<BookRegisteredEventV1> @event)
        => new()
        {
            Id = @event.Data.BookId,
            Title = @event.Data.Title,
            Author = @event.Data.Author
        };
}
