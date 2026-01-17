using Pulse.Annotations;
using Pulse.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Events;

namespace Pulse.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.State;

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
            BookCheckedOutEventV1 bookCheckedOutEventV1 => Apply(bookCheckedOutEventV1),
            _ => throw new InvalidOperationException($"Unknown event for {nameof(BookState)}."),
        };
    }

    private BookState Apply(BookRegisteredEventV1 @event) => this with
    {
        Id = @event.BookId,
        Title = @event.Title,
        Author = @event.Author
    };

    private BookState Apply(BookCheckedOutEventV1 @event) => this with
    {
        Status = BookStatus.CheckedOut,
        UserId = @event.UserId
    };
}

