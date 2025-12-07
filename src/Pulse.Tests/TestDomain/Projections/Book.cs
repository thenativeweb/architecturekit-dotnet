using Pulse.Annotations;
using Pulse.Projecting;
using Pulse.Tests.TestDomain.Events;

namespace Pulse.Tests.TestDomain.Projections;

/// <summary>
///   Projection that might be used in a book catalog for searching.
/// </summary>
public record Book : CollectionProjection<Book, Guid>
{
    public string Title { get; private init; } = null!;
    public string Author { get; private init; } = null!;

    protected override Book Apply(IEventData @event)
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

    public override Guid GetId(Event @event) => @event.Subject.GuidFromLevel(1);
}

