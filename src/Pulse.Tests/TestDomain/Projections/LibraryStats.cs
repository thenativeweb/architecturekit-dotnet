using Pulse.Annotations;
using Pulse.Projecting;
using Pulse.Tests.TestDomain.Events;
using Pulse.Tests.TestDomain.Models;

namespace Pulse.Tests.TestDomain.Projections;

/// <summary>
///   This projection might be used for library statistics.
/// </summary>
public record LibraryStats : IInstanceProjection<LibraryStats>
{
  private Dictionary<uint, BookState> _states = [];

  public int TotalBooksRegistered => _states.Count;
  public int TotalBooksAvailable => _states.Count(b => b.Value is BookState.Available);
  public int TotalBooksReserved => _states.Count(b => b.Value is BookState.Reserved);
  public int TotalBooksCheckedOut => _states.Count(b => b.Value is BookState.CheckedOut);

  public LibraryStats Apply(IEventData evnt)
  {
    return evnt switch
    {
      BookRegisteredEventV1 bookRegisteredEventV1 => Apply(bookRegisteredEventV1),
      BookReservedEventV1 bookReservedEventV1 => Apply(bookReservedEventV1),
      BookCheckedOutEventV1 bookCheckedOutEventV1 => Apply(bookCheckedOutEventV1),
      BookReturnedEventV1 bookReturnedEventV1 => Apply(bookReturnedEventV1),
      _ => throw new InvalidOperationException($"Unknown event for {nameof(LibraryStats)}"),
    };
  }

  private LibraryStats Apply(BookRegisteredEventV1 evnt) => this with
  {
    _states = new Dictionary<uint, BookState>(_states) { [evnt.BookId] = BookState.Available }
  };

  private LibraryStats Apply(BookReservedEventV1 evnt) => this with
  {
    _states = new Dictionary<uint, BookState>(_states) { [evnt.BookId] = BookState.Reserved }
  };

  private LibraryStats Apply(BookCheckedOutEventV1 evnt) => this with
  {
    _states = new Dictionary<uint, BookState>(_states) { [evnt.BookId] = BookState.CheckedOut }
  };

  private LibraryStats Apply(BookReturnedEventV1 evnt) => this with
  {
    _states = new Dictionary<uint, BookState>(_states) { [evnt.BookId] = BookState.Available }
  };
}
