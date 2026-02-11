using Pulse.Projecting;
using Pulse.Tests.TestDomain.Events;

namespace Pulse.Tests.TestDomain.Projections.Search;

/// <summary>
///   Projection that might be used in a book catalog for searching.
/// </summary>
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

public class BookLostEventV1Reducer : IDeletionReducer<BookLostEventV1, Book, Guid>
{
    public Guid GetId(Event<BookLostEventV1> @event) => @event.Subject.GuidFromLevel(1);
}
