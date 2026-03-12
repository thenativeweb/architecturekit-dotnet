using Pulse.Replaying;
using Pulse.Tests.TestDomain.Events;

namespace Pulse.Tests.TestDomain.State;

/// <summary>
///   This model could be used on the write-side to protect invariants.
/// </summary>
public record BookState : State<Guid>
{
    public string Title { get; init; } = null!;
    public string Author { get; init; } = null!;
    public Guid? UserId { get; init; }
    public BookStatus Status { get; init; }
}

public class BookRegisteredEventV1Reducer : ICreatingReducer<BookState, Guid, BookRegisteredEventV1>
{
    public BookState Create(Event<BookRegisteredEventV1> @event)
        => new()
        {
            Id = @event.Data.BookId,
            Title = @event.Data.Title,
            Author = @event.Data.Author
        };
}

public class BookReservedEventV1Reducer : IUpdatingReducer<BookState, Guid, BookReservedEventV1>
{
    public BookState Apply(BookState state, Event<BookReservedEventV1> @event) =>
        state with { Status = BookStatus.Reserved, UserId = @event.Data.UserId };
}

public class BookCheckedOutEventV1Reducer : IUpdatingReducer<BookState, Guid, BookCheckedOutEventV1>
{
    public BookState Apply(BookState state, Event<BookCheckedOutEventV1> @event) =>
        state with { Status = BookStatus.CheckedOut, UserId = @event.Data.UserId };
}

public class BookReturnedEventV1Reducer : IUpdatingReducer<BookState, Guid, BookReturnedEventV1>
{
    public BookState Apply(BookState state, Event<BookReturnedEventV1> @event) =>
        state with { Status = BookStatus.Available, UserId = null };
}
