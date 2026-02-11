using System.Collections.Immutable;
using Pulse.Projecting;
using Pulse.Tests.TestDomain.Events;

namespace Pulse.Tests.TestDomain.Projections.UserBookHistory;

/// <summary>
///   This projection might be used to show a user's book borrowing history.
/// </summary>
public record UserBookHistory : Projection<Guid>
{
    public ImmutableList<UserBookAction> Actions { get; init; } = [];

    public int CheckedOutBooksCount => Actions
        .OrderByDescending(a => a.TimeStamp)
        .GroupBy(a => a.BookId)
        .Select(a => a.First())
        .Count(a => a.Action is UserAction.CheckedOut);
}

public record UserBookAction(
    Guid BookId,
    DateTime TimeStamp,
    UserAction Action
);

public class UserSignedUpEventV1Reducer : ICreationReducer<UserSignedUpEventV1, UserBookHistory, Guid>
{
    public UserBookHistory Create(Event<UserSignedUpEventV1> @event)
        => new() { Id = @event.Data.UserId };
}

public class BookReservedEventV1Reducer : IUpdateReducer<BookReservedEventV1, UserBookHistory, Guid>
{
    public UserBookHistory Update(Event<BookReservedEventV1> @event, UserBookHistory state) =>
        state with
        {
            Actions = state
                .Actions
                .Add(new UserBookAction(@event.Data.BookId, @event.Time.Date, UserAction.Reserved))
        };

    public Guid GetId(Event<BookReservedEventV1> @event) => @event.Data.UserId;
}

public class BookCheckedOutEventV1Reducer : IUpdateReducer<BookCheckedOutEventV1, UserBookHistory, Guid>
{
    public UserBookHistory Update(Event<BookCheckedOutEventV1> @event, UserBookHistory state) =>
        state with
        {
            Actions = state
                .Actions
                .Add(new UserBookAction(@event.Data.BookId, @event.Time.Date, UserAction.CheckedOut))
        };

    public Guid GetId(Event<BookCheckedOutEventV1> @event) => @event.Data.UserId;
}

public class BookReturnedEventV1Reducer : IUpdateReducer<BookReturnedEventV1, UserBookHistory, Guid>
{
    public UserBookHistory Update(Event<BookReturnedEventV1> @event, UserBookHistory state) =>
        state with
        {
            Actions = state
                .Actions
                .Add(new UserBookAction(@event.Data.BookId, @event.Time.Date, UserAction.Returned))
        };

    public Guid GetId(Event<BookReturnedEventV1> @event) => @event.Data.UserId;
}
