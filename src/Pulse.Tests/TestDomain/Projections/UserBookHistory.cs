using Pulse.Annotations;
using Pulse.Projecting;
using Pulse.Tests.TestDomain.Events;

namespace Pulse.Tests.TestDomain.Projections;

/// <summary>
///   This projection might be used to show a user's book borrowing history.
/// </summary>
public record UserBookHistory : ICollectionProjection<UserBookHistory, Guid>
{
  public record UserBookAction(
    uint BookId,
    DateTime TimeStamp,
    UserAction Action
  );
  
  public Guid Id { get; private init; }
  public IList<UserBookAction> Actions { get; private init; } = [];

  public int CheckedOutBooksCount => Actions
    .OrderByDescending(a => a.TimeStamp)
    .GroupBy(a => a.BookId)
    .Select(a => a.First())
    .Count(a => a.Action is UserAction.CheckedOut);

  public UserBookHistory Apply(IEventData evnt)
  {
    return evnt switch
    {
      BookReservedEventV1 bookReservedEventV1 => Apply(bookReservedEventV1),
      BookCheckedOutEventV1 bookCheckedOutEventV1 => Apply(bookCheckedOutEventV1),
      BookReturnedEventV1 bookReturnedEventV1 => Apply(bookReturnedEventV1),
      _ => throw new InvalidOperationException($"Unknown event for {nameof(UserBookHistory)}"),
    };
  }

  private UserBookHistory Apply(BookReservedEventV1 evnt) => this with
  {
    Id = evnt.UserId,
    Actions = [..Actions, new UserBookAction(evnt.BookId, DateTime.UtcNow, UserAction.Reserved)]
  };

  private UserBookHistory Apply(BookCheckedOutEventV1 evnt) => this with
  {
    Id = evnt.UserId,
    Actions = [..Actions, new UserBookAction(evnt.BookId, DateTime.UtcNow, UserAction.CheckedOut)],
  };

  private UserBookHistory Apply(BookReturnedEventV1 evnt) => this with
  {
    Id = evnt.UserId,
    Actions = [..Actions, new UserBookAction(evnt.BookId, DateTime.UtcNow, UserAction.Returned)]
  };

  public static Guid GetId(Event evnt)
    => evnt.Data switch
    {
      BookReservedEventV1 bookReservedEventV1 => bookReservedEventV1.UserId,
      BookCheckedOutEventV1 bookCheckedOutEventV1 => bookCheckedOutEventV1.UserId,
      BookReturnedEventV1 bookReturnedEventV1 => bookReturnedEventV1.UserId,
      _ => throw new InvalidOperationException($"Unknown event for {nameof(UserBookHistory)}")
    };
}
