# Welcome to Pulse

## Overview

Pulse is a lightweight event sourcing library for .NET applications, built on top of EventSourcingDb from the native web.
It provides a simple and efficient way to implement event sourcing patterns in your Microsoft DI powered apps.

### Assumptions Pulse is build on

- You are using EventSourcingDb as your event store.
- You are using Microsoft Dependency Injection (DI) for managing your app's dependencies.
- Pulse does not impose any architectural patterns on your app like CQRS or DDD (although those are highly recommended).
- Pulse does not provide a persistence mechanism for projections, because you most probably want to bring your own based on your experience and requirements (e.g., SQL, NoSQL, in-memory, cache-based, etc.).
- Pulse does not provide an event publishing mechanism, you need to handle that yourself (e.g., via message brokers like MediatR, RabbitMQ, Kafka, etc.).

You can find example code on how to integrate with well-known libraries and techniques (REST, GraphQL, MediatR, MassTransit, Postgres via EF, MongoDB, etc.) in the `Pulse.Examples.*` projects.

### Features

- Simple annotations for event types, enabling automatic discovery and event (data) deserialization
- Central configuration of application-specific event properties (e.g. source)
- Automatic event signature verification with public key (opt-in)
- Convention-based event schema registration (opt-in)
- Automatic replay mechanism (opt-in, see advanced features)
- Automatic projection mechanism (opt-in, see advanced features)
- Supporting resuming from last checkpoint on disconnects (opt-in, see advanced features)


## Quick start

### 1. Install the EventSourcingDb and Pulse NuGet packages:

```
dotnet add package EventSourcingDb
dotnet add package EventSourcingDb.Pulse
```

### 2. Model Domain events

Annotate your event types with the `EventType` attribute and mark them with the `IEventData` interface:

```csharp
[EventType("de.pulse.tests.book-registered.v1")]
public record BookRegisteredEventV1(
  uint BookId,
  string Title,
  string Author
) : IEventData;
```

### 3. Interact with the event store

Inject the `IEventStore` in your command handlers, services etc. to write events:

```csharp
var bookRegisteredEvent = new BookRegisteredEventV1(
    1,
    "LOTR",
    "J.R.R Tolkien"
);
var bookRegisteredEventCandidate = new EventCandidate(
    new Subject("/books/1"),
    bookRegisteredEvent
);

await eventStore.StoreEvents(
    [bookRegisteredEventCandidate],
    [new IsSubjectPristinePrecondition(subject)],
    cancellationToken
);
```

Use the `GetEvents` method to read events and replay them to obtain your state.

```csharp
var events = await eventStore.GetEvents(
    new Subject("/books/1");,
    new ReadEventsOptions(true),
    cancellationToken
);
```

### 4. Define projectors

Implement the `IProjector` interface to asynchronously project events to your read models.
Each projector will be called at runtime for each event.

```csharp
public record Book(
  uint BookId,
  string Title,
  string Author
);

public class BookProjector(
  IBookRepository bookRepository
) : IProjector
{
    public async Task Project<TEvent>(
        Event<TEvent> @event,
        CancellationToken cancellationToken
    ) where TEvent : class, IEventData
    {
        return @event.Data switch
        {
            BookRegisteredEventV1 e => await bookRepository.Create(new Book(e.BookId, e.Title, e.Author), cancellationToken),
            // Handle other event types for books here
        };
    }
}
```

### 5. Register everything in your DI container

```csharp
services.AddEventSourcingDb(configuration);

var assembly = typeof(Program).Assembly; // The assembly containing your event types

services.AddPulse(configuration, [assembly])
  .WithDefaultCheckpointStore()
  .AddProjector<BookProjector>();

services.AddScoped<IBookRepository, BookRepository>(); // Your implementation of the repository for the read model
```

## Optional configuration features

### Require events

By setting the `RequireEvents` to `true`, Pulse will throw an exception if there are event types in the event store
that are not registered in the application.
This is useful to prevent situations where events are deleted from the codebase accidentally, leading to data loss during replays and projections.

### Schema discovery and registration

You can register JSON schemas for your event types by embedding the files into your assembly (via `.csproj`):

```xml
  <ItemGroup>
    <EmbeddedResource Include="TestDomain\EventSchemas\BookCheckedOutEventV1.schema.json"/>
  </ItemGroup>
```
For the schemas to be discovered correctly, the file name must start with the name of the C# type and end with `.schema.json`.
However, it can be located in any folder.

Opt in to schema registration by setting `AutoRegisterEventSchemas` to `true` in the configuration.

By setting `RequireSchemasForAllEvents` to `true`, Pulse will throw an exception if there are event types without corresponding schemas.
This is useful to ensure that all event types are properly documented and validated, and that there are no typos in the schema file names.

### Event verification

The EventSourcingDb has strong support for event signing and verification.
Pulse can automatically verify event signatures if you provide public key file path and configure the `EventVerificationPolicy` option accordingly.


## Advanced features

Pulse provides advanced features that may solve common scenarios and reduce boilerplate code.

### State replaying

To let Pulse replay into states automatically, define state data model inheriting from `State<TId>`:

```csharp
public record BookState : State<Guid>
{
    public string Title { get; init; } = null!;
    public string Author { get; init; } = null!;
    public Guid? UserId { get; init; } // User who reserved or checked out the book
    public BookStatus Status { get; init; }
}
```

Next, write reducers to let Pulse know how to create and update the state based on events.

```csharp
public class BookRegisteredEventV1Reducer : ICreatingReducer<BookState, Guid, BookRegisteredEventV1>
{
    public BookState Create(Event<BookRegisteredEventV1> @event)
        => new()
        {
            Id = @event.Data.BookId,
            Title = @event.Data.Title,
            Author = @event.Data.Author
        };
}

public class BookCheckedOutEventV1Reducer : IUpdatingReducer<BookState, Guid, BookCheckedOutEventV1>
{
    public BookState Apply(BookState state, Event<BookCheckedOutEventV1> @event) =>
        state with { Status = BookStatus.Reserved, UserId = @event.Data.UserId };
}
```
Instead of getting events and replaying them manually, you now can use the `ReplayToCurrentState` method on the `IEventStore` to get the current state.

Make sure to use reducers from the `Pulse.Replaying` namespace.

### Projecting

The same mechanism applies to projections, you define projections and reducers - but there is one more step.
Contrary to states (on the write-side), projections (on the read-side) are persisted, so you need to implement you own `IProjectionDataStore<TProjection, TId>`.
Based on projections, reducers and your data store, Pulse will create appropriate projectors and automatically project events to your read models.

```csharp
public record Book : Projection<Guid>
{
    public string Title { get; init; } = null!;
    public string Author { get; init; } = null!;
}

public class BookRegisteredEventV1Reducer : ICreatingReducer<Book, Guid, BookRegisteredEventV1>
{
    public Book Create(Event<BookRegisteredEventV1> @event) =>
        new()
        {
            Id = @event.Data.BookId,
            Title = @event.Data.Title,
            Author = @event.Data.Author
        };
}

public class BookLostEventV1Reducer : IUpdatingReducer<Book, Guid, BookLostEventV1>
{
    public Book? Apply(Book projection, Event<BookLostEventV1> @event) => null;

    public Guid GetId(Event<BookLostEventV1> @event) => @event.Subject.GuidFromLevel(1);
}
```

Make sure to use reducers from the `Pulse.Projecting` namespace.

To register the projections, use the corresponding extension methods:

```csharp
services.AddPulse(configuration, [assembly])
    .AddProjection<Book, Guid, InMemoryProjectionRepository<Book, Guid>, IProjectionRepository<Book, Guid>>()
```

The fourth type parameter is the type of the interface to register together with the implementation of the data store (third type parameter).
Typically, you will want to use this in you controllers, query handlers, etc. to get the projected data on request.
See the example projects for reference.

### Checkpoints

If you wish to resume event observation and projecting after disconnects (e.g. transient errors or container restarts), you need to implement and register
the `ICheckpointStore` interface, which is used by Pulse to load and save the last processed event id.

You can use the provided in-memory `DefaultCheckpointStore` for testing and prototyping.

### Event publishing

Use an implementation of the `IEventPublisher` interface to integrate with your preferred message broker and publish events to other systems.
This interface looks like the `IProjector` interface, but the implementation is called after all projections have been run successfully.

Register the publisher in the Pulse configuration:

```csharp
services.AddPulse(configuration, [assembly])
    .AddEventPublisher<YourEventPublisher>();
```

