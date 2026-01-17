# Welcome to Pulse

## Overview

Pulse is a lightweight event sourcing library for .NET applications, built on top of EventSourcingDb from the
native web.
It provides a simple and efficient way to implement event sourcing patterns in your Microsoft DI powered apps.

### Assumptions Pulse is build on

- You are using EventSourcingDb as your event store.
- You are using Microsoft Dependency Injection (DI) for managing your app's dependencies.
- Pulse does not impose any architectural patterns on your app like CQRS or DDD (although those are highly recommended).
- Pulse does not provide a persistence mechanism for projections, you need to bring your own (e.g., SQL, NoSQL,
  in-memory, cache-based, etc.).
- Pulse does not provide an event publishing mechanism, you need to handle that yourself (e.g., via message brokers like
  MediatR, RabbitMQ, Kafka, etc.).

### Features

- Simple annotations for event types, enabling automatic discovery and event data deserialization
- Convention-based event schema registration (opt-in)
- Replay mechanism
- Automatic projection mechanism, supporting resuming from last checkpoint on disconnects
- Central configuration of application-specific event properties (e.g. source)
- Automatic event signature verification with public key (opt-in)


## Getting started

### 1. Install the EventSourcingDb and Pulse NuGet packages:

```
dotnet add package EventSourcingDb
dotnet add package EventSourcingDb.Pulse
```

### 2. Write your own stuff

#### 2.1 Domain events

Annotate your event types with the `EventType` attribute and mark them with the `IEventData` interface:

```csharp
[EventType("de.pulse.tests.book-registered.v1")]
public record BookRegisteredEventV1(
  uint BookId,
  string Title,
  string Author
) : IEventData;

[EventType("de.pulse.tests.book-checked-out.v1")]
public record BookCheckedOutEventV1(
  uint BookId,
  Guid UserId
) : IEventData;
```

#### 2.2 State

States are used on the write side of the app, they are replayed by synchronously replaying events.
By implementing the `IState<T>` interface, you specify how to obtain your state from the event stream.
However, the name and shape of your record is up to you.

```csharp
public record BookState : IState<BookState>
{
  public uint Id { get; private init; }
  public string Title { get; private init; } = null!;
  public BookState State { get; private init; }
  public Guid? UserId { get; private init; }

  public BookState Apply(IEventData @event)
  {
    return @event switch
    {
      BookRegisteredEventV1 bookRegisteredEventV1 => Apply(bookRegisteredEventV1),
      BookCheckedOutEventV1 bookCheckedOutEventV1 => Apply(bookCheckedOutEventV1),
      _ => throw new InvalidOperationException($"Unknown event for {nameof(Book)}"),
    };
  }

  private BookState Apply(BookRegisteredEventV1 @event) => this with
  {
    Id = @event.BookId,
    Title = @event.Title,
    Author = @event.Author
  };

  private BookState Apply(BookCheckedOutEventV1 @event) => this with
  {
    State = BookState.CheckedOut,
    UserId = @event.UserId
  };
}
```

In your command handlers, services or whatever style you prefer, you can use the `IEventStore` interface to get either the current state or the full autit trail:

```csharp
var subject = new Subject($"/books/{command.BookId}");
var bookState = await eventStore.GetCurrentState<BookState>(subject, cancellationToken);
var bookStateAuditTrail = await eventStore.GetAuditTrail<BookState>(subject, cancellationToken);
```

#### 2.3 Projections

Projections are used on the read side of the app, they are updated by continuously and asynchronously observing events.
Implement the `CollectionProjection<T, TId>` and `InstanceProjection<T>` abstract records.
Notice how projections work very similar to states.
The big difference is that projections don't belong to a single subject, but are built from events across multiple subjects.
Therefore, projections need two know:
- Which events to use for replaying. This is done under the hood using reflection: Relevant event types are deduced from public or private methods with a single argument of type `IEventData`.
- For instance projections: How to Need to get the instance id from a given event. This is what the `GetId` method is for.

```csharp
public record UserBookHistory : ICollectionProjection<UserBookHistory, Guid>
{
  public Guid Id { get; private init; }
  public IList<UserBookAction> Actions { get; private init; } = [];

  public int CheckedOutBooksCount => Actions
    .OrderByDescending(a => a.TimeStamp)
    .GroupBy(a => a.BookId)
    .Select(a => a.First())
    .Count(a => a.Action is UserAction.CheckedOut);

  public UserBookHistory Apply(IEventData @event)
  {
    return @event switch
    {
      BookReservedEventV1 bookReservedEventV1 => Apply(bookReservedEventV1),
      BookCheckedOutEventV1 bookCheckedOutEventV1 => Apply(bookCheckedOutEventV1),
      BookReturnedEventV1 bookReturnedEventV1 => Apply(bookReturnedEventV1),
      _ => throw new InvalidOperationException($"Unknown event for {nameof(UserBookHistory)}"),
    };
  }

  private UserBookHistory Apply(BookReservedEventV1 @event) => this with
  {
    Id = @event.UserId,
    Actions = [..Actions, new UserBookAction(@event.BookId, DateTime.UtcNow, UserAction.Reserved)]
  };

  private UserBookHistory Apply(BookCheckedOutEventV1 @event) => this with
  {
    Id = @event.UserId,
    Actions = [..Actions, new UserBookAction(@event.BookId, DateTime.UtcNow, UserAction.CheckedOut)],
  };

  private UserBookHistory Apply(BookReturnedEventV1 @event) => this with
  {
    Id = @event.UserId,
    Actions = [..Actions, new UserBookAction(@event.BookId, DateTime.UtcNow, UserAction.Returned)]
  };

  public static Guid GetId(Event @event)
    => @event.Data switch
    {
      BookReservedEventV1 bookReservedEventV1 => bookReservedEventV1.UserId,
      BookCheckedOutEventV1 bookCheckedOutEventV1 => bookCheckedOutEventV1.UserId,
      BookReturnedEventV1 bookReturnedEventV1 => bookReturnedEventV1.UserId,
      _ => throw new InvalidOperationException($"Unknown event for {nameof(UserBookHistory)}")
    };

  public record UserBookAction(
    uint BookId,
    DateTime TimeStamp,
    UserAction Action
  );
}
```

#### 2.4. Data stores to persist projections

This is done by implementing and registering the `ICollectionProjectionDataStore<T, TId>` and
`IInstanceProjectionDataStore<T>` interfaces, which are used by Pulse to load and save projections.
Add your own methods (Filter, GetAll, etc.) as you like.
Use interface segregation if possible to ensure the upsert method is only used by Pulse and not your code.
Check out `InMemoryCollectionProjectionRepository<T, TId>` in the `Pulse.Defaulrs` to get started quickly.

#### 2.5 Data store to persist checkpoints

If you wish to resume event observation and projecting after disconnects (e.g. transient errors or container restarts), you need to implement and register
the `ICheckpointStore` interface, which is used by Pulse to load and save the last processed event id.

You can use the provided in-memory `DefaultCheckpointStore` for testing and prototyping.


### 3. Register everything in your DI container

You need two things:
- EventSourcingDb
- Pulse, together with your projections and data stores/repositories

```csharp
services.AddEventSourcingDb(configuration);

services.AddPulse(configuration, [typeof(BookCheckedOutEventV1).Assembly])
  .WithDefaultCheckpointStore()
  .AddCollectionProjection<UserBookHistory, Guid, InMemoryCollectionProjectionRepository<UserBookHistory, Guid>>(ServiceLifetime.Singleton);
```

Note that an in memory projection repository is registered here for demonstration purposes.
In order not to lose it's state, it must be registered as a singleton.
Your implementations making use of persistent storage should use scoped or transient lifetimes.

### 4. Profit!

Use the provided services in the following ways:
- Inject the `IReplayService<T>` to synchronously replay events/reconstruct models (think CQRS write side).
- Inject the `IEventStore` to interact with the EventSourcingDb, e.g. write events.
- Inject your own projection data stores/repositories to get up-to-date projections (think CQRS read side).


## Optional features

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


## Roadmap

- Snapshots
- Event publishing abstraction


