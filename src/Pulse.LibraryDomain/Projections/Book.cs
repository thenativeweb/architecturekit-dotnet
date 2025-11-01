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

  public Book Apply(IEventData evnt)
  {
    return evnt switch
    {
      BookRegisteredEventV1 bookRegisteredEventV1 => Apply(bookRegisteredEventV1),
      _ => throw new InvalidOperationException($"Unknown event for {nameof(Book)}"),
    };
  }

  private Book Apply(BookRegisteredEventV1 evnt) => this with
  {
    Id = evnt.BookId,
    Title = evnt.Title,
    Author = evnt.Author
  };
  
  public static Guid GetId(Event evnt) => evnt.Subject.GuidFromLevel(1);
}
