using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingKit.Projecting;
using EventSourcingKit.Tests.TestDomain.Events;

namespace EventSourcingKit.Tests.TestDomain.Projections.UserBookHistory;

/// <summary>
///     This projection might be used to show a user's book borrowing history.
/// </summary>
public record UserBookHistory : Projection<Guid>
{
    public IEnumerable<UserBookAction> Actions { get; init; } = [];
    public Dictionary<Guid, DateTime> DueDates { get; init; } = [];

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

public class UserSignedUpEventV1Reducer : ICreateReducer<UserBookHistory, Guid, UserSignedUpEventV1>
{
    public UserBookHistory Create(Event<UserSignedUpEventV1> @event) =>
        new() { Id = @event.Data.UserId };
}

public class BookReservedEventV1Reducer : IUpdateReducer<UserBookHistory, Guid, BookReservedEventV1>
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

public class BookCheckedOutEventV1Reducer(
    WeekendAndHolidayCalendarService calendarService
) : IAsyncUpdateReducer<UserBookHistory, Guid, BookCheckedOutEventV1>
{
    public async Task<UserBookHistory> Apply(
        UserBookHistory projection,
        Event<BookCheckedOutEventV1> @event,
        CancellationToken cancellationToken
    )
    {
        var dueDate = @event.Time.Date.AddDays(DueDatePolicy.Days);
        var correctedDueDate = await calendarService.GetNextWorkDay(dueDate, cancellationToken);

        return projection with
        {
            Actions =
            [
                ..projection.Actions, new UserBookAction(@event.Data.BookId, @event.Time.Date, UserAction.CheckedOut)
            ],
            DueDates = new Dictionary<Guid, DateTime>(projection.DueDates) { [@event.Data.BookId] = correctedDueDate }
        };
    }

    public Guid GetId(Event<BookCheckedOutEventV1> @event) => @event.Data.UserId;
}

public class BookReturnedEventV1Reducer : IUpdateReducer<UserBookHistory, Guid, BookReturnedEventV1>
{
    public UserBookHistory Apply(UserBookHistory projection, Event<BookReturnedEventV1> @event)
    {
        var dueDates = new Dictionary<Guid, DateTime>(projection.DueDates);
        dueDates.Remove(@event.Data.BookId);

        return projection with
        {
            Actions =
            [
                ..projection.Actions, new UserBookAction(@event.Data.BookId, @event.Time.Date, UserAction.Returned)
            ],
            DueDates = dueDates
        };
    }

    public Guid GetId(Event<BookReturnedEventV1> @event) => @event.Data.UserId;
}
