# ArchitectureKit

Building blocks for DDD-based applications with CQRS and event sourcing in .NET, on top of [EventSourcingDB](https://www.eventfoundation.io/products/eventsourcingdb) – a purpose-built database for event sourcing.

ArchitectureKit covers both sides of an event-sourced application: commands, events, and the state to decide on for writing, and projections, views, and queries for reading. An optional package answers commands and queries over HTTP with ASP.NET Core, and another one provides helpers for testing.

The complete documentation of ArchitectureKit, including preconditions, views, projections, queries, handling errors, testing, and HTTP, is available at **[https://www.eventfoundation.io/docs/architecturekit/dotnet](https://www.eventfoundation.io/docs/architecturekit/dotnet)**.

## Getting Started

ArchitectureKit needs .NET 10 or later, and a running EventSourcingDB. To start one on your machine, see the [quickstart of EventSourcingDB](https://www.eventfoundation.io/docs/eventsourcingdb/quickstart).

Install the package:

```shell
dotnet add package ArchitectureKit
```

ArchitectureKit depends on the client SDK for EventSourcingDB, so NuGet adds it along with the kit, in a version that fits it, and you do not add it yourself.

Create an EventSourcingDB client, and a store with the client and the source to use for all events you write:

```csharp
using ArchitectureKit;
using EventSourcingDb;

var client = new Client(new Uri("http://localhost:3000"), "secret");
var store = new Store(client, "https://library.eventsourcingdb.io");
```

Define a command, which describes what someone wants to do, an event, which describes what has happened, and the state that a command is decided on. Since C# allows types in `Program.cs` only after its statements, put them into a file of their own, such as `Book.cs`:

```csharp
using ArchitectureKit;

public sealed record AcquireBook(string BookId, string Title, string Author, string Isbn) : ICommand
{
    public string Subject => $"/books/{BookId}";

    public IReadOnlyList<Precondition> Preconditions => [Precondition.OnStateRead()];
}

public sealed record BookAcquired(string Title, string Author, string Isbn) : IEvent<BookAcquired>
{
    public static string EventType => "io.eventsourcingdb.library.book-acquired";
}

public sealed record Book(bool IsAcquired);
```

Back in `Program.cs`, define how events change the state:

```csharp
var bookState = new State<Book>(new Book(false))
    .Evolve<BookAcquired>((book, _) => book with { IsAcquired = true });
```

Connect the state with the decision made on it:

```csharp
var acquireBook = Decider.For(bookState, (AcquireBook command, Book book) =>
{
    if (book.IsAcquired)
    {
        throw new DomainException($"The book {command.BookId} has already been acquired.");
    }

    return [new BookAcquired(command.Title, command.Author, command.Isbn)];
});
```

Execute the command:

```csharp
var writtenEvents = await store.ExecuteAsync(
    acquireBook,
    new AcquireBook("42", "2001 – A Space Odyssey", "Arthur C. Clarke", "978-0756906788"));
```

For everything else, see the **[complete documentation](https://www.eventfoundation.io/docs/architecturekit/dotnet)**.
