using Pulse.Replaying;
using Pulse.Tests.TestDomain.Events;

namespace Pulse.Tests.TestDomain.State;

/// <summary>
///   This model could be used on the writing (or command) side to protect invariants.
/// </summary>
public record BookState : State<Guid>
{
    public string Title { get; init; } = null!;
    public string Author { get; init; } = null!;
    public Guid? UserId { get; init; }
    public BookStatus Status { get; init; }
}

public class BookRegisteredEventV1Reducer : ICreationReducer<BookRegisteredEventV1, BookState, Guid>
{
    public BookState Create(Event<BookRegisteredEventV1> @event)
        => new()
        {
            Id = @event.Data.BookId,
            Title = @event.Data.Title,
            Author = @event.Data.Author
        };
}

public class BookReservedEventV1Reducer : IUpdateReducer<BookReservedEventV1, BookState, Guid>
{
    public BookState Update(Event<BookReservedEventV1> @event, BookState state) =>
        state with { Status = BookStatus.Reserved, UserId = @event.Data.UserId };

    public Guid GetId(Event<BookReservedEventV1> @event) => @event.Subject.GuidFromLevel(1);
}

public class BookCheckedOutEventV1Reducer : IUpdateReducer<BookCheckedOutEventV1, BookState, Guid>
{
    public BookState Update(Event<BookCheckedOutEventV1> @event, BookState state) =>
        state with { Status = BookStatus.CheckedOut, UserId = @event.Data.UserId };

    public Guid GetId(Event<BookCheckedOutEventV1> @event) => @event.Subject.GuidFromLevel(1);
}

public class BookReturnedEventV1Reducer : IUpdateReducer<BookReturnedEventV1, BookState, Guid>
{
    public BookState Update(Event<BookReturnedEventV1> @event, BookState state) =>
        state with { Status = BookStatus.Available, UserId = null };

    public Guid GetId(Event<BookReturnedEventV1> @event) => @event.Subject.GuidFromLevel(1);
}
