using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Pulse.Annotations;
using Pulse.LibraryDomain.Events;
using Pulse.Projecting;

namespace Pulse.LibraryDomain.Projections;

/// <summary>
///   Projection that might be used in a book catalog for searching.
/// </summary>
public record Book : ICollectionProjection<Book, Guid>
{
    public Guid Id { get; private init; }
    public string Title { get; private init; } = null!;
    public string Author { get; private init; } = null!;

    public Book Apply(IEventData @event)
    {
        return @event switch
        {
            BookRegisteredEventV1 bookRegisteredEventV1 => Apply(bookRegisteredEventV1),
            _ => throw new InvalidOperationException($"Unknown event for {nameof(Book)}."),
        };
    }

    private Book Apply(BookRegisteredEventV1 @event) => this with
    {
        Id = @event.BookId,
        Title = @event.Title,
        Author = @event.Author
    };

    public static Guid GetId(Event @event) => @event.Subject.GuidFromLevel(1);
}
