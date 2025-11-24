using Pulse.Annotations;
using Pulse.LibraryDomain.Events;
using Pulse.Projecting;

namespace Pulse.LibraryDomain.Projections;

/// <summary>
///   This projection might be used for library statistics.
/// </summary>
public record LibraryStats : IInstanceProjection<LibraryStats>
{
        private Dictionary<Guid, BookState> _states = [];

        public int TotalBooksRegistered => _states.Count;
        public int TotalBooksAvailable => _states.Count(b => b.Value is BookState.Available);
        public int TotalBooksReserved => _states.Count(b => b.Value is BookState.Reserved);
        public int TotalBooksCheckedOut => _states.Count(b => b.Value is BookState.CheckedOut);

        public LibraryStats Apply(IEventData @event)
        {
            return @event switch
            {
                BookRegisteredEventV1 bookRegisteredEventV1 => Apply(bookRegisteredEventV1),
                BookReservedEventV1 bookReservedEventV1 => Apply(bookReservedEventV1),
                BookCheckedOutEventV1 bookCheckedOutEventV1 => Apply(bookCheckedOutEventV1),
                BookReturnedEventV1 bookReturnedEventV1 => Apply(bookReturnedEventV1),
                _ => throw new InvalidOperationException($"Unknown event for {nameof(LibraryStats)}."),
            };
        }

        private LibraryStats Apply(BookRegisteredEventV1 @event) => this with
        {
            _states = new Dictionary<Guid, BookState>(_states) { [@event.BookId] = BookState.Available }
        };

        private LibraryStats Apply(BookReservedEventV1 @event) => this with
        {
            _states = new Dictionary<Guid, BookState>(_states) { [@event.BookId] = BookState.Reserved }
        };

        private LibraryStats Apply(BookCheckedOutEventV1 @event) => this with
        {
            _states = new Dictionary<Guid, BookState>(_states) { [@event.BookId] = BookState.CheckedOut }
        };

        private LibraryStats Apply(BookReturnedEventV1 @event) => this with
        {
            _states = new Dictionary<Guid, BookState>(_states) { [@event.BookId] = BookState.Available }
        };
}
