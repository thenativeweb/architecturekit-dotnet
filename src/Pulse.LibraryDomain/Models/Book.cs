using Pulse.Annotations;
using Pulse.LibraryDomain.Events;

namespace Pulse.LibraryDomain.Models;

/// <summary>
///   This model could be used on the writing (or command) side to protect invariants.
/// </summary>
public record Book : IReplayable<Book>
{
        public Guid Id { get; private init; }
        public string Title { get; private init; } = null!;
        public string Author { get; private init; } = null!;
        public Guid? UserId { get; private init; }
        public BookState State { get; private init; }

        public Book Apply(IEventData @event)
        {
            return @event switch
            {
                BookRegisteredEventV1 bookRegisteredEventV1 => Apply(bookRegisteredEventV1),
                BookReservedEventV1 bookReservedEventV1 => Apply(bookReservedEventV1),
                BookCheckedOutEventV1 bookCheckedOutEventV1 => Apply(bookCheckedOutEventV1),
                BookReturnedEventV1 bookReturnedEventV1 => Apply(bookReturnedEventV1),
                _ => throw new InvalidOperationException($"Unknown event for {nameof(Book)}."),
            };
        }

        private Book Apply(BookRegisteredEventV1 @event) => this with
        {
            Id = @event.BookId,
            Title = @event.Title,
            Author = @event.Author
        };

        private Book Apply(BookReservedEventV1 @event) => this with
        {
            State = BookState.Reserved,
            UserId = @event.UserId
        };

        private Book Apply(BookCheckedOutEventV1 @event) => this with
        {
            State = BookState.CheckedOut,
            UserId = @event.UserId
        };

        private Book Apply(BookReturnedEventV1 _) => this with
        {
            State = BookState.Available,
            UserId = null
        };
}
