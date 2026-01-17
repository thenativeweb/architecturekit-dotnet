using Pulse.Annotations;
using Pulse.Tests.TestDomain.Events;

namespace Pulse.Tests.TestDomain.Projections;

/// <summary>
///   This projection might be used for library statistics.
/// </summary>
public record LibraryStats : InstanceProjection<LibraryStats>
{
    private Dictionary<Guid, BookStatus> _states = [];

    public int TotalBooksRegistered => _states.Count;
    public int TotalBooksAvailable => _states.Count(b => b.Value is BookStatus.Available);
    public int TotalBooksReserved => _states.Count(b => b.Value is BookStatus.Reserved);
    public int TotalBooksCheckedOut => _states.Count(b => b.Value is BookStatus.CheckedOut);

    protected override LibraryStats Apply(IEventData @event)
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
        _states = new Dictionary<Guid, BookStatus>(_states) { [@event.BookId] = BookStatus.Available }
    };

    private LibraryStats Apply(BookReservedEventV1 @event) => this with
    {
        _states = new Dictionary<Guid, BookStatus>(_states) { [@event.BookId] = BookStatus.Reserved }
    };

    private LibraryStats Apply(BookCheckedOutEventV1 @event) => this with
    {
        _states = new Dictionary<Guid, BookStatus>(_states) { [@event.BookId] = BookStatus.CheckedOut }
    };

    private LibraryStats Apply(BookReturnedEventV1 @event) => this with
    {
        _states = new Dictionary<Guid, BookStatus>(_states) { [@event.BookId] = BookStatus.Available }
    };
}

