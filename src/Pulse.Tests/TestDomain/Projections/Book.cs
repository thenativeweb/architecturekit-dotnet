using Pulse.Annotations;
using Pulse.Projecting;
using Pulse.Tests.TestDomain.Events;

namespace Pulse.Tests.TestDomain.Projections;

/// <summary>
///   Projection that might be used in a book catalog for searching.
/// </summary>
public record Book : ICollectionProjection<Book, uint>
{
  public uint Id { get; private init; }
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
  
  public static uint GetId(Event evnt) => evnt.Subject.UintFromLevel(1);
}
