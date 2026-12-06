# ArchitectureKit

Building blocks for DDD-based applications with CQRS and event sourcing in .NET, on top of [EventSourcingDB](https://www.eventfoundation.io/products/eventsourcingdb) – a purpose-built database for event sourcing.

ArchitectureKit covers both sides of an event-sourced application: commands, events, and the state to decide on for writing, and projections, views, and queries for reading.

## Getting Started

ArchitectureKit needs .NET 10 or later, and a running EventSourcingDB. To start one on your machine, see the [quickstart of EventSourcingDB](https://www.eventfoundation.io/docs/eventsourcingdb/quickstart).

Install the package:

```shell
dotnet add package ArchitectureKit
```

Define an event, which describes what has happened:

```csharp
using ArchitectureKit;

public sealed record BookAcquired(string Title, string Author, string Isbn) : IEvent<BookAcquired>
{
    public static string EventType => "io.eventsourcingdb.library.book-acquired";
}
```

EventSourcingDB checks every event against the schema of its event type. ArchitectureKit derives the schema from the event, so that it describes exactly what is written:

```csharp
var eventSchema = EventSchema.Of<BookAcquired>();
```

Define a command, which asks for something to be done to a subject, and declares under which preconditions its events may be written:

```csharp
public sealed record BorrowBook(string BookId, string ReaderId) : ICommand
{
    public string Subject => $"/books/{BookId}";

    public IReadOnlyList<Precondition> Preconditions => [Precondition.OnStateRead()];
}
```

Define the state a command decides on, together with the rules that build it from events:

```csharp
public sealed record BookBorrowed(string ReaderId) : IEvent<BookBorrowed>
{
    public static string EventType => "io.eventsourcingdb.library.book-borrowed";
}

public sealed record Book(string? BorrowedBy);

var bookState = new State<Book>(new Book(null))
    .Ignore<BookAcquired>()
    .Evolve<BookBorrowed>((book, borrowed) => book with { BorrowedBy = borrowed.ReaderId });
```

Define a decider, which decides on a command given the state, and returns the events to write, or refuses the command:

```csharp
var borrowBook = Decider.For(bookState, (BorrowBook command, Book book) =>
{
    if (book.BorrowedBy is not null)
    {
        throw new DomainException($"The book {command.BookId} is already borrowed.");
    }

    return [new BookBorrowed(command.ReaderId)];
});
```

To check a decision without a database, build the state from the events it is decided on:

```csharp
var book = bookState.Replay(new BookAcquired("2001 – A Space Odyssey", "Arthur C. Clarke", "978-0756906788"));
var events = await borrowBook.DecideAsync(new BorrowBook("42", "jane"), book);
```

To work with EventSourcingDB, create a client, and a store with the client and the source to use for all events you write:

```csharp
using EventSourcingDb;

var client = new Client(new Uri("http://localhost:3000"), "secret");
var store = new Store(client, "https://library.eventsourcingdb.io");
```

Register the schemas of the events on every start. For an event type that the database knows already, this checks that the registered schema is still the same:

```csharp
await store.RegisterSchemasAsync(bookState.Schemas);
```

Execute the command, which reads the state of its subject, lets the decider decide on it, and writes the events under the preconditions of the command:

```csharp
var writtenEvents = await store.ExecuteAsync(borrowBook, new BorrowBook("42", "jane"));
```

In an application with a host, register the client and the store with the container instead:

```csharp
using ArchitectureKit.DependencyInjection;
using EventSourcingDb.DependencyInjection;

builder.Services.AddEventSourcingDb(builder.Configuration);
builder.Services.AddArchitectureKit(builder.Configuration);
```

Both read their options from the configuration, which is checked when the application starts:

```json
{
  "EventSourcingDb": {
    "BaseUrl": "http://localhost:3000",
    "ApiToken": "secret"
  },
  "ArchitectureKit": {
    "Source": "https://library.eventsourcingdb.io"
  }
}
```

## Reading Events

To read events as they are stored, for a read that neither a state nor a projection fits, call `ReadAsync` with the subjects to read. `Subjects.Exact` reads a single subject, `Subjects.Tree` reads a subject and every subject below it:

```csharp
await foreach (var @event in store.ReadAsync(Subjects.Tree("/books")))
{
    Console.WriteLine($"{@event.Id}: {@event.Type}");
}
```

Every event is verified before it is handed out, and no upcaster runs. The database is asked only once the events are enumerated, every enumeration reads anew, and stopping the enumeration stops reading.

Read options bound and order a read: `LowerBound.FromEvent`, `LowerBound.AfterEvent`, and `LowerBound.FromLatestEvent` set where it starts, `UpperBound.UpToEvent` and `UpperBound.BeforeEvent` where it ends, and `ReadOrder.NewestFirst` reverses the order. For example, to read the page of 20 events before the first event of the current page:

```csharp
var previousPage = await store
    .ReadAsync(Subjects.Exact("/books/42"), new ReadOptions
    {
        UpperBound = UpperBound.BeforeEvent(firstEventId),
        Order = ReadOrder.NewestFirst,
    })
    .Take(20)
    .ToListAsync();
```

`ReadAsync` checks the options when it is called, before the database is asked: a bound whose ID is not a revision throws a `NotARevisionException`, bounds that leave no room for an event throw an `EmptyRangeException`, and options that contradict each other, such as `FromLatestEvent` read newest first, throw an `ArgumentException`. To check options without reading, for example before recording who reads, call their `Check` method.

The ID of an event is its revision, a number that grows with every event written. `Revision.Of` returns the revision of a write, which is the highest ID of the events written, and `Revision.Compare` compares two revisions as numbers.

To work with the data of a stored event, decode it into its event type with `Envelope.Decode`, which hands out the event together with the metadata it was stored with. `Envelope.Of` wraps a stored event as it is:

```csharp
var envelope = Envelope.Decode<BookBorrowed>(@event);

Console.WriteLine($"{envelope.Data.ReaderId} borrowed the book at {envelope.Time}.");
```

## Testing

To test deciders without a database, and to start a database for the tests that need one, install the testing package:

```shell
dotnet add package ArchitectureKit.Testing
```

### Testing Deciders

Give the decider the events that have happened so far, let it decide on a command, and check the decision:

```csharp
using ArchitectureKit.Testing;
using static ArchitectureKit.Testing.Fixture;

[Fact]
public async Task BorrowsABook()
{
    var decision = await Given(borrowBook, new BookAcquired("2001 – A Space Odyssey", "Arthur C. Clarke", "978-0756906788"))
        .WhenAsync(new BorrowBook("42", "jane"));

    decision
        .ThenEvents(new BookBorrowed("jane"))
        .ThenPreconditions(Precondition.OnStateRead());
}
```

`WhenAsync` checks the command as `ExecuteAsync` does, and refuses the same events, such as one that the state has no rule for. The decision then holds the exception the store would throw, as it holds an exception the decider throws.

Every assertion returns the decision, so that assertions can be chained, and throws an `ExpectationFailedException` if its expectation does not hold, which fails the test in every test framework, and which xUnit reports as a failed assertion:

- `ThenEvents` expects exactly the given events, in this order, and compares them as the store writes them, by their event type and their data as JSON.
- `ThenNothing` expects neither events nor an exception.
- `ThenSomeEvent`, `ThenEveryEvent`, and `ThenNoEvent` check the events with a function: at least one of them has to match, every one of them and at least one, or none.
- `ThenFailed` expects an exception of the given type, or of a type derived from it, such as `ThenFailed<DomainException>()`, and optionally one that a function accepts.
- `ThenPreconditions` expects exactly the given preconditions, in this order.
- `ThenState` hands over the state the command was decided on, for example to check it with the assertions of the test framework.

### Testing Upcasters

To test an upcaster, hand over the events as the database stores them with `GivenStored`, which runs them through the upcasters of the state, as reading from the database does. `Stored.Event` creates such an event from a typed event, or from an event type and its data, for example of an older event type. The following example assumes a state that upcasts `book-lent`, an older event type, to `book-borrowed` with `UpcastWith`:

```csharp
var decision = await GivenStored(borrowBook,
        Stored.Event("/books/42", "0", new BookAcquired("2001 – A Space Odyssey", "Arthur C. Clarke", "978-0756906788")),
        Stored.Event("/books/42", "1", "io.eventsourcingdb.library.book-lent", new JsonObject { ["lentTo"] = "jane" }))
    .WhenAsync(new BorrowBook("42", "john"));

decision.ThenFailed<DomainException>();
```

To create several typed events of a subject at once, numbered from 0, call `Stored.Events`, or `Stored.EventsAt` to number them from a given ID and time. To wrap a typed event in an envelope, as a projection hands it to a view, call `Stored.Envelope`.

### Testing with a Database

For the tests that need a real database, such as one that runs a command from end to end, `TestDatabase` starts one in a container. `GetSharedStoreAsync` returns a store on a database that all tests of the process share, which the first test that asks for it starts, and registers the given schemas:

```csharp
[Fact]
public async Task BorrowsABookFromEndToEnd()
{
    var store = await TestDatabase.GetSharedStoreAsync("https://library.eventsourcingdb.io", bookState.Schemas);

    await store.ExecuteAsync(borrowBook, new BorrowBook(Guid.NewGuid().ToString(), "jane"));
}
```

The tests share the events as well, so a test writes to subjects of its own, for example with a random ID in them, and reads only from those. A test that reads more than that needs a database of its own, which `StartIsolatedAsync` starts, and which stops once it is disposed of:

```csharp
await using var database = await TestDatabase.StartIsolatedAsync();
var store = await database.GetStoreAsync("https://library.eventsourcingdb.io", bookState.Schemas);
```

For a test that connects by itself, such as one that starts the whole application, a database has a `BaseUrl` and an `ApiToken`. Its `GetClient` method returns a client, for example to write an event that no command would.

The container runs the image `thenativeweb/eventsourcingdb` with the tag that the environment variable `EVENTSOURCINGDB_IMAGE_TAG` names, or `latest` without it. The database runs without a signing key, so a store that verifies signatures cannot read its events. Testcontainers removes every container once the tests are over.
