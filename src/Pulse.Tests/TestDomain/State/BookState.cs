using Pulse.Annotations;
using Pulse.Tests.TestDomain.Events;

namespace Pulse.Tests.TestDomain.State;

/// <summary>
///   This model could be used on the writing (or command) side to protect invariants.
/// </summary>
public record BookState : IReplayable<BookState>
{
    public Guid Id { get; private init; }
    public string Title { get; private init; } = null!;
    public string Author { get; private init; } = null!;
    public Guid? UserId { get; private init; }
    public BookStatus Status { get; private init; }

    public BookState Apply(IEventData @event)
    {
        return @event switch
        {
            BookRegisteredEventV1 bookRegisteredEventV1 => Apply(bookRegisteredEventV1),
            BookReservedEventV1 bookReservedEventV1 => Apply(bookReservedEventV1),
            BookCheckedOutEventV1 bookCheckedOutEventV1 => Apply(bookCheckedOutEventV1),
            BookReturnedEventV1 bookReturnedEventV1 => Apply(bookReturnedEventV1),
            _ => throw new InvalidOperationException($"Unknown event for {nameof(BookState)}."),
        };
    }

    private BookState Apply(BookRegisteredEventV1 @event) => this with
    {
        Id = @event.BookId,
        Title = @event.Title,
        Author = @event.Author
    };

    private BookState Apply(BookReservedEventV1 @event) => this with { Status = BookStatus.Reserved, UserId = @event.UserId };

    private BookState Apply(BookCheckedOutEventV1 @event) => this with
    {
        Status = BookStatus.CheckedOut,
        UserId = @event.UserId
    };

    private BookState Apply(BookReturnedEventV1 _) => this with { Status = BookStatus.Available, UserId = null };
}

