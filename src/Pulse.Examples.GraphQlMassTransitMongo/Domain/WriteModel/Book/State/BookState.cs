using Pulse.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Events;
using Pulse.Replaying;

namespace Pulse.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.State;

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

public class BookCheckedOutEventV1Reducer : IUpdateReducer<BookCheckedOutEventV1, BookState, Guid>
{
    public BookState Update(Event<BookCheckedOutEventV1> @event, BookState state) =>
        state with { Status = BookStatus.Reserved, UserId = @event.Data.UserId };

    public Guid GetId(Event<BookCheckedOutEventV1> @event) => @event.Subject.GuidFromLevel(1);
}
