using System;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Events;
using EventSourcingKit.Replaying;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.State;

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

public class BookRegisteredEventV1Reducer : ICreateReducer<BookState, Guid, BookRegisteredEventV1>
{
    public BookState Create(Event<BookRegisteredEventV1> @event)
        => new()
        {
            Id = @event.Data.BookId,
            Title = @event.Data.Title,
            Author = @event.Data.Author
        };
}

public class BookCheckedOutEventV1Reducer : IUpdateReducer<BookState, Guid, BookCheckedOutEventV1>
{
    public BookState Apply(BookState state, Event<BookCheckedOutEventV1> @event) =>
        state with { Status = BookStatus.Reserved, UserId = @event.Data.UserId };
}
