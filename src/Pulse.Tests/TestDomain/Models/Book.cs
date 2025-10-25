using Pulse.Annotations;
using Pulse.Tests.TestDomain.Events;

namespace Pulse.Tests.TestDomain.Models;

/// <summary>
///   This model could be used on the writing (or command) side to protect invariants.
/// </summary>
public record Book : IReplayable<Book>
{
  public uint Id { get; private init; }
  public string Title { get; private init; } = null!;
  public string Author { get; private init; } = null!;
  public Guid? UserId { get; private init; }
  public BookState State { get; private init; }

  public Book Apply(IEventData evnt)
  {
    return evnt switch
    {
      BookRegisteredEventV1 bookRegisteredEventV1 => Apply(bookRegisteredEventV1),
      BookReservedEventV1 bookReservedEventV1 => Apply(bookReservedEventV1),
      BookCheckedOutEventV1 bookCheckedOutEventV1 => Apply(bookCheckedOutEventV1),
      BookReturnedEventV1 bookReturnedEventV1 => Apply(bookReturnedEventV1),
      _ => throw new InvalidOperationException($"Unknown event for {nameof(Book)}"),
    };
  }

  private Book Apply(BookRegisteredEventV1 evnt) => this with
  {
    Id = evnt.BookId,
    Title = evnt.Title,
    Author = evnt.Author
  };

  private Book Apply(BookReservedEventV1 evnt) => this with
  {
    State = BookState.Reserved,
    UserId = evnt.UserId
  };

  private Book Apply(BookCheckedOutEventV1 evnt) => this with
  {
    State = BookState.CheckedOut,
    UserId = evnt.UserId
  };

  private Book Apply(BookReturnedEventV1 evnt) => this with
  {
    State = BookState.Available,
    UserId = null
  };
}
