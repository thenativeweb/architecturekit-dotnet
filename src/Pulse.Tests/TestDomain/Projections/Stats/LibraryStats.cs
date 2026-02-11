using System.Collections.Immutable;
using Pulse.Projecting;
using Pulse.Tests.TestDomain.Events;

namespace Pulse.Tests.TestDomain.Projections.Stats;

/// <summary>
///   This projection might be used for library statistics.
/// </summary>
public record LibraryStats : Projection<string>
{
    public ImmutableDictionary<Guid, BookStatus> States { get; init; } = [];

    public int TotalBooksRegistered => States.Count;
    public int TotalBooksAvailable => States.Count(b => b.Value is BookStatus.Available);
    public int TotalBooksReserved => States.Count(b => b.Value is BookStatus.Reserved);
    public int TotalBooksCheckedOut => States.Count(b => b.Value is BookStatus.CheckedOut);
}

public class BookRegisteredEventV1Reducer : ICreationReducer<BookRegisteredEventV1, LibraryStats, string>
{
    public LibraryStats Create(Event<BookRegisteredEventV1> @event)
        => new()
        {
            Id = "stats",
            States = new Dictionary<Guid, BookStatus> { [@event.Data.BookId] = BookStatus.Available }
                .ToImmutableDictionary()
        };
}

public class BookReservedEventV1Reducer : IUpdateReducer<BookReservedEventV1, LibraryStats, string>
{
    public LibraryStats Update(Event<BookReservedEventV1> @event, LibraryStats state) =>
        state with { States = state.States.Add(@event.Data.BookId, BookStatus.Reserved) };

    public string GetId(Event<BookReservedEventV1> @event) => "stats";
}

public class BookCheckedOutEventV1Reducer : IUpdateReducer<BookCheckedOutEventV1, LibraryStats, string>
{
    public LibraryStats Update(Event<BookCheckedOutEventV1> @event, LibraryStats state) =>
        state with { States = state.States.Add(@event.Data.BookId, BookStatus.CheckedOut) };

    public string GetId(Event<BookCheckedOutEventV1> @event) => "stats";
}

public class BookReturnedEventV1Reducer : IUpdateReducer<BookReturnedEventV1, LibraryStats, string>
{
    public LibraryStats Update(Event<BookReturnedEventV1> @event, LibraryStats state) =>
        state with { States = state.States.Add(@event.Data.BookId, BookStatus.Available) };

    public string GetId(Event<BookReturnedEventV1> @event) => "stats";
}
