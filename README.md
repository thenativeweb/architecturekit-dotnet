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
