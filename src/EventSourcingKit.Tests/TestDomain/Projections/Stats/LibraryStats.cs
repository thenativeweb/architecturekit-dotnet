using System;
using System.Collections.Generic;
using System.Linq;
using EventSourcingKit.Projecting;
using EventSourcingKit.Tests.TestDomain.Events;

namespace EventSourcingKit.Tests.TestDomain.Projections.Stats;

/// <summary>
///   This projection might be used for library statistics.
/// </summary>
public record LibraryStats : Projection<string>
{
    public IReadOnlyDictionary<Guid, BookStatus> States { get; init; } = null!;

    public int TotalBooksRegistered => States.Count;
    public int TotalBooksAvailable => States.Count(b => b.Value is BookStatus.Available);
    public int TotalBooksReserved => States.Count(b => b.Value is BookStatus.Reserved);
    public int TotalBooksCheckedOut => States.Count(b => b.Value is BookStatus.CheckedOut);
}

public class BookRegisteredEventV1Reducer : ICreateReducer<LibraryStats, string, BookRegisteredEventV1>
{
    public LibraryStats Create(Event<BookRegisteredEventV1> @event) =>
        new()
        {
            Id = "stats",
            States = new Dictionary<Guid, BookStatus> { [@event.Data.BookId] = BookStatus.Available }
                .AsReadOnly()
        };
}

public class BookReservedEventV1Reducer : IUpdateReducer<LibraryStats, string, BookReservedEventV1>
{
    public LibraryStats Apply(LibraryStats projection, Event<BookReservedEventV1> @event) =>
        projection with
        {
            States = new Dictionary<Guid, BookStatus>(projection.States) { [@event.Data.BookId] = BookStatus.Reserved }
                .AsReadOnly()
        };

    public string GetId(Event<BookReservedEventV1> @event) => "stats";
}

public class BookCheckedOutEventV1Reducer : IUpdateReducer<LibraryStats, string, BookCheckedOutEventV1>
{
    public LibraryStats Apply(LibraryStats projection, Event<BookCheckedOutEventV1> @event) =>
        projection with
        {
            States =
            new Dictionary<Guid, BookStatus>(projection.States) { [@event.Data.BookId] = BookStatus.CheckedOut }
                .AsReadOnly()
        };

    public string GetId(Event<BookCheckedOutEventV1> @event) => "stats";
}

public class BookReturnedEventV1Reducer : IUpdateReducer<LibraryStats, string, BookReturnedEventV1>
{
    public LibraryStats Apply(LibraryStats projection, Event<BookReturnedEventV1> @event) =>
        projection with
        {
            States = new Dictionary<Guid, BookStatus>(projection.States) { [@event.Data.BookId] = BookStatus.Available }
                .AsReadOnly()
        };

    public string GetId(Event<BookReturnedEventV1> @event) => "stats";
}
