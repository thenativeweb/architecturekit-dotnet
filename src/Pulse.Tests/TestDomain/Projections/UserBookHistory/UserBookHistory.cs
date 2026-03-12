using Pulse.Projecting;
using Pulse.Tests.TestDomain.Events;

namespace Pulse.Tests.TestDomain.Projections.UserBookHistory;

/// <summary>
///   This projection might be used to show a user's book borrowing history.
/// </summary>
public record UserBookHistory : Projection<Guid>
{
    public IEnumerable<UserBookAction> Actions { get; init; } = [];

    public int CheckedOutBooksCount => Actions
        .OrderBy(a => a.TimeStamp)
        .GroupBy(a => a.BookId)
        .Select(a => a.Last())
        .Count(a => a.Action is UserAction.CheckedOut);
}

public record UserBookAction(
    Guid BookId,
    DateTime TimeStamp,
    UserAction Action
);

public class UserSignedUpEventV1Reducer : ICreatingReducer<UserBookHistory, Guid, UserSignedUpEventV1>
{
    public UserBookHistory Create(Event<UserSignedUpEventV1> @event) =>
        new() { Id = @event.Data.UserId };
}

public class BookReservedEventV1Reducer : IUpdatingReducer<UserBookHistory, Guid, BookReservedEventV1>
{
    public UserBookHistory Apply(UserBookHistory projection, Event<BookReservedEventV1> @event) =>
        projection with
        {
            Actions =
            [
                ..projection.Actions, new UserBookAction(@event.Data.BookId, @event.Time.Date, UserAction.Reserved)
            ]
        };

    public Guid GetId(Event<BookReservedEventV1> @event) => @event.Data.UserId;
}

public class BookCheckedOutEventV1Reducer : IUpdatingReducer<UserBookHistory, Guid, BookCheckedOutEventV1>
{
    public UserBookHistory Apply(UserBookHistory projection, Event<BookCheckedOutEventV1> @event) =>
        projection with
        {
            Actions =
            [
                ..projection.Actions, new UserBookAction(@event.Data.BookId, @event.Time.Date, UserAction.CheckedOut)
            ]
        };

    public Guid GetId(Event<BookCheckedOutEventV1> @event) => @event.Data.UserId;
}

public class BookReturnedEventV1Reducer : IUpdatingReducer<UserBookHistory, Guid, BookReturnedEventV1>
{
    public UserBookHistory Apply(UserBookHistory projection, Event<BookReturnedEventV1> @event) =>
        projection with
        {
            Actions =
            [
                ..projection.Actions, new UserBookAction(@event.Data.BookId, @event.Time.Date, UserAction.Returned)
            ]
        };

    public Guid GetId(Event<BookReturnedEventV1> @event) => @event.Data.UserId;
}
