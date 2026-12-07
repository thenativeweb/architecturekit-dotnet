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

## Projections

A projection applies events to a read model. Define it with `TypedProjection`, which hands every event to the handler registered for its type, with its data decoded, in an envelope with the metadata the event was stored with:

```csharp
var titles = new Dictionary<string, string>();

var catalogProjection = new TypedProjection()
    .On<BookAcquired>(envelope => titles[envelope.Subject] = envelope.Data.Title);
```

The event type is taken from the event, so that it is written exactly once. **Events without a handler are skipped**, since a projection usually reads far more events than it cares about. A handler that works asynchronously, such as one that writes to a database, takes a `CancellationToken` as well, as in `On<BookAcquired>(async (envelope, cancellationToken) => ...)`. To see the same events as the state, run them through the same upcasters with `UpcastWith`. If the data of an event cannot be read, the projection throws a `PermanentException`, while the exception of a handler comes unchanged.

A projection that has to see every event as it is stored, for example to log it, implements `IProjection` directly, or is created from a function with `Projection.From`:

```csharp
var logProjection = Projection.From((@event, cancellationToken) =>
{
    Console.WriteLine($"{@event.Subject} {@event.Type}");

    return Task.CompletedTask;
});
```

To apply every event that is stored, for example in a batch job, call `CatchUpProjectionAsync` with the subjects and the projection. It returns once every stored event is applied, rather than following the events that are written afterwards:

```csharp
await store.CatchUpProjectionAsync(Subjects.Tree("/books"), catalogProjection);
```

Every event is verified before it is applied. If the projection fails to apply an event, catching up throws a `ProjectionFailedException`, whose `EventId` names the event, and whose inner exception is the failure, which keeps its category. Canceling catching up throws an `OperationCanceledException`, so that a read model that is only partly built never looks complete.

### Running Projections

To keep a read model up to date, start the projection with `StartProjection`, which takes the same arguments, together with optional `ProjectionOptions`. It runs the projection in the background, and returns a `ProjectionRun` at once. The run first applies every event that is stored, and then follows the events that are written afterwards, until its token is canceled. An application usually answers queries only once its read models have caught up, since a half-built read model answers wrongly rather than slowly, so wait for that with `ProjectionRun.WaitCaughtUpAsync`:

```csharp
using var stopping = new CancellationTokenSource();

var catalogRun = store.StartProjection(
    Subjects.Tree("/books"),
    catalogProjection,
    new ProjectionOptions { Name = "catalog" },
    stopping.Token);

await ProjectionRun.WaitCaughtUpAsync([catalogRun]);

// Start to answer queries.
```

The name is optional. It tells the projection apart in the observer of reconnects and in the log (see below), and an empty one throws an `ArgumentException`. Without a token, the run goes on until the process ends.

`WaitCaughtUpAsync` waits until every run has applied the events that were stored when it started. It waits for all of them at once, and throws a `ProjectionNotCaughtUpException` as soon as one of them ends before it has caught up. The exception names the projection by its name, or, without one, by the subject it reads, and its inner exception is the failure the run ended with, which keeps its category. A run that was stopped by canceling its token has no failure, so the exception has no inner exception then. Canceling the token of `WaitCaughtUpAsync` throws an `OperationCanceledException`, and stops the waiting, but not the runs.

*Note that a run that has caught up counts as caught up, even if it has ended since. If several things keep the runs from catching up by the time `WaitCaughtUpAsync` looks, a run that failed comes first, the first of them among the given runs, the token of `WaitCaughtUpAsync` comes next, and a run that was stopped comes last.*

For finer control, the run offers what `WaitCaughtUpAsync` waits for. `CaughtUp` is a task that completes once the run has caught up, only once, and stays completed while the run reconnects later on. `Completion` is a task that completes once the run has ended: successfully if its token was canceled, which is how a projection is stopped, and with the failure it ended with otherwise. If the projection fails to apply an event in a way that trying again will not fix, the run ends with a `ProjectionFailedException`, as catching up does. A run that ends before it has caught up ends `CaughtUp` as well, which then fails with the same failure, or is canceled. To wait until the run ends, as a process does that runs nothing else, await `Completion`.

*Note that if the database cannot be reached at the start, the run keeps trying, and `CaughtUp` does not complete. To wait for a limited time only, hand `WaitCaughtUpAsync` a token that is canceled after a while, such as one of a `CancellationTokenSource` that was created with a delay.*

If reading fails with a `TransientException`, or the projection throws one, the run waits, and then goes on after the last event it has applied, until its token is canceled. That includes a stream that ends, for example because the database restarts, or because a load balancer ends long-lived connections, since the database never ends a stream on its own. It includes a connection that stalls as well, on which nothing, not even a heartbeat of the database, has arrived for the stall timeout of the client, which is 30 seconds by default. The delay starts at one second, doubles with every attempt in a row, and never exceeds one minute. It starts over once the projection has applied an event again, or has caught up and followed the stream for longer than the initial delay, even if no event arrived. That way, a load balancer that ends long-lived connections regularly does not hold back a quiet projection, while a database that fails before the projection has caught up, or within the initial delay after, is given ever more time. A failure that trying again will not fix, for example a rejected API token, ends the run.

To use other delays, or to learn about every attempt, set the options of the store:

```csharp
var store = new Store(client, "https://library.eventsourcingdb.io", new StoreOptions
{
    InitialReconnectDelay = TimeSpan.FromMilliseconds(500),
    MaxReconnectDelay = TimeSpan.FromSeconds(30),
    ReconnectObserver = reconnect =>
        Console.WriteLine($"Reading {reconnect.Subject} again in {reconnect.Delay}, attempt {reconnect.Attempt}."),
});
```

The observer receives a `Reconnect` with the name of the projection, or `null` if it has none, the subject it reads, the failure, how long it waits, and the attempt, which counts the attempts in a row, starting at one. The attempt starts over together with the delay, so it stays at one while a load balancer ends long-lived connections regularly. The observer is called on the task of the run, which waits for it, and an exception it throws ends the run. Besides, a store that has a logger logs every attempt as a warning, with the failure. The store gets the logger from the container, or as the last argument of its constructor.

*Note that an initial delay of zero or less throws an `ArgumentException`, since the projections would then read again without any pause, and so does a maximum delay below the initial one, or above 49.17:02:47.294, the longest that .NET waits for.*

To find out where a run stands, read its `Status`, a `ProjectionStatus` with these properties:

- `Phase` is `CatchingUp`, `Live`, `Reconnecting`, or `Stopped`.
- `Since` is when the phase began. For `Reconnecting`, that is when the disruption began, not when the latest attempt did.
- `Error` is why the run is reconnecting or has stopped, or `null` if the run was stopped by canceling its token.
- `Attempts` counts the attempts within the current disruption. Unlike the attempt of a `Reconnect`, it starts over whenever the run has caught up, even if the stream ends again within the initial delay.
- `Revision` is the ID of the last event the run has applied and committed.
- `HasCaughtUp` tells whether the run has caught up at least once. Like `CaughtUp`, it stays `true` while the run reconnects later on.

```csharp
var status = catalogRun.Status;

if (status.Phase == Phase.Reconnecting && DateTimeOffset.UtcNow - status.Since > TimeSpan.FromMinutes(5))
{
    // The read model has not been up to date for more than five minutes.
}
```

### Resuming Projections

A projection starts from the first event every time, which fits a read model held in memory. For a read model that keeps its data, a projection can resume where it stopped instead. If the read model can store a checkpoint, but not together with the data, implement `IResumableProjection`, whose `GetCheckpointAsync` returns the ID of the last event saved, or `null` if there is none, and whose `SaveCheckpointAsync` saves it. To keep the handlers of a typed projection, hold one, and hand the events on to it:

```csharp
public sealed class BookTable : IResumableProjection
{
    private readonly TypedProjection _projection = new TypedProjection()
        .On<BookAcquired>((envelope, cancellationToken) => throw new NotImplementedException());

    public Task ApplyAsync(Event @event, CancellationToken cancellationToken) =>
        _projection.ApplyAsync(@event, cancellationToken);

    public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) =>
        throw new NotImplementedException();

    public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}
```

*Note that the checkpoint is saved after the events have been applied. After a crash, events may therefore be applied a second time, so applying an event must be idempotent.*

How a projection is driven is decided by the method that drives it, not by the interfaces it implements. **`CatchUpProjectionAsync` applies every event from the first one**, also to a resumable projection, without reading or saving its checkpoint. To resume a projection, call `CatchUpResumableProjectionAsync` or `StartResumableProjection` instead, which take the same arguments, and which the compiler accepts only for an `IResumableProjection`:

```csharp
var bookTableRun = store.StartResumableProjection(Subjects.Tree("/books"), bookTable);
```

If the read model can store the data and the checkpoint together, as a relational database can, implement `ITransactionalProjection` instead. A transactional projection applies events only within a transaction, so it has no `ApplyAsync` of its own. `BeginAsync` starts a transaction, which applies the events, and commits them together with the ID of the last event, or rolls them back. With Npgsql, the transaction holds a transaction of the database, and builds the handlers on it:

```csharp
public sealed class TransactionalBookTable(NpgsqlDataSource dataSource) : ITransactionalProjection
{
    public async Task<string?> GetCheckpointAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT event_id FROM checkpoint");

        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    public async Task<ITransaction> BeginAsync(CancellationToken cancellationToken)
    {
        var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        return new BookTableTransaction(connection, await connection.BeginTransactionAsync(cancellationToken));
    }
}

public sealed class BookTableTransaction : ITransaction
{
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;
    private readonly TypedProjection _projection;

    public BookTableTransaction(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
        _projection = new TypedProjection()
            .On<BookAcquired>(async (envelope, cancellationToken) =>
            {
                await using var command = new NpgsqlCommand("INSERT INTO books (subject, title) VALUES ($1, $2)", _connection, _transaction);
                command.Parameters.Add(new NpgsqlParameter { Value = envelope.Subject });
                command.Parameters.Add(new NpgsqlParameter { Value = envelope.Data.Title });
                await command.ExecuteNonQueryAsync(cancellationToken);
            });
    }

    public Task ApplyAsync(Event @event, CancellationToken cancellationToken) =>
        _projection.ApplyAsync(@event, cancellationToken);

    public async Task CommitAsync(string lastEventId, CancellationToken cancellationToken)
    {
        await using (var command = new NpgsqlCommand(
            "INSERT INTO checkpoint (id, event_id) VALUES (1, $1) ON CONFLICT (id) DO UPDATE SET event_id = excluded.event_id",
            _connection,
            _transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { Value = lastEventId });
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await _transaction.CommitAsync(cancellationToken);
    }

    public Task RollbackAsync(CancellationToken cancellationToken) =>
        _transaction.RollbackAsync(cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
```

*Note that `RollbackAsync` is not called after `CommitAsync` fails, since the transaction may have been committed after all. Every transaction is disposed in the end, though, and Npgsql rolls back a transaction that is disposed without a commit, so `CommitAsync` needs no rollback of its own.*

To catch up with a transactional projection, or to run one, call `CatchUpTransactionalProjectionAsync` or `StartTransactionalProjection`, which take the same arguments. A transaction is rolled back if reading breaks off, an event fails its verification, the projection fails to apply an event, or catching up or the run is canceled. If rolling back fails as well, the `ProjectionFailedException` holds that failure as its `RollbackFailure`, alongside the failure that made it roll back, never instead of it.

### Batching Events

By default, the checkpoint is saved, or the transaction is committed, after every event. While a projection catches up, for example when it starts for the first time, that takes a lot longer than needed. To apply several events at once while catching up, implement the `CatchUpBatchSize` property of `IResumableProjection` or `ITransactionalProjection`, and return how many:

```csharp
public int CatchUpBatchSize => 1000;
```

The default is `1`, and anything below `1` counts as `1`. For a transactional projection, a batch is one transaction, so a failure rolls back all of its events, and catching up again starts after the last commit. Once a run follows the events that are written, it saves the checkpoint, or commits, after every event again, whatever the batch size, since a batch would only fill up once more events arrive, which may take long.

*Note that a resumable projection may apply up to that many events a second time after a crash.*

### Hosting Projections

In an application with a host, register the projections with the container instead of starting them yourself. The application starts them once it starts, and stops them once it stops:

```csharp
builder.Services.AddProjection<CatalogProjection>(Subjects.Tree("/books"), new ProjectionOptions { Name = "catalog" });
builder.Services.AddResumableProjection<BookTable>(Subjects.Tree("/books"));
```

The projection is the one the container holds, or, if it holds none, one that is created with the services its constructor needs. To create it yourself, hand over a function instead, which gets the container:

```csharp
builder.Services.AddTransactionalProjection(
    Subjects.Tree("/books"),
    serviceProvider => new BookTable(serviceProvider.GetRequiredService<NpgsqlDataSource>()));
```

Either way, the projection is created once the application starts, from the root of the container, since it runs as long as the application does. To use services that live for a scope only, it needs a scope of its own. An empty name throws an `ArgumentException` right away, when the projection is registered.

The application does not wait for the projections to catch up while it starts, since it would not even answer health checks until then. To wait for that, for example before it answers queries, get the runs from the container, as `ProjectionRuns`, which holds them in the order the projections were registered, and hand them to `WaitCaughtUpAsync`:

```csharp
var runs = app.Services.GetRequiredService<ProjectionRuns>();

await ProjectionRun.WaitCaughtUpAsync(runs);
```

*Note that `ProjectionRuns` is empty until the application has started.*

While the application stops, it stops the projections, and waits until their runs have ended, or until it should no longer stop gracefully, once the shutdown timeout of the host has passed.

A run tries again by itself whatever may pass (see [Running Projections](#running-projections)). If it fails for good nonetheless, for example because the API token is rejected, or because the projection fails to apply an event, the application logs that as critical, with the failure, and stops, as it does when a `BackgroundService` fails. That way, the read model does not answer from where the run stopped from now on, and whatever runs the application, such as Kubernetes or systemd, can start it anew. A run that ends because the application stops stops nothing.

## Views

A view holds a read model that queries read from. Every view hands out its items with `AllAsync` of `IView<TItem>`, and a view that finds an item by its key implements `IKeyedView<TKey, TItem>`, which adds `GetAsync`. A query takes these interfaces rather than a concrete view, so that a view in a database can stand in for one in memory later on, and filters, orders, and projects the items with the operators of LINQ:

```csharp
public static async Task<List<string>> BorrowedTitlesAsync(IView<CatalogEntry> catalog, CancellationToken cancellationToken) =>
    await catalog.AllAsync(cancellationToken)
        .Where(entry => entry.BorrowedBy is not null)
        .Select(entry => entry.Title)
        .ToListAsync(cancellationToken);
```

The kit ships one view, `InMemoryView`, which holds its items in memory, each under a key that it takes from the item with the given function. Since it keeps no checkpoint, its projection is rebuilt on every start. The projection changes it with the envelope of the event it applies:

```csharp
public sealed record CatalogEntry(string Subject, string Title, string? BorrowedBy = null);

var catalog = new InMemoryView<string, CatalogEntry>(entry => entry.Subject);

var catalogProjection = new TypedProjection()
    .On<BookAcquired>(envelope => catalog.Insert(envelope, new CatalogEntry(envelope.Subject, envelope.Data.Title)))
    .On<BookBorrowed>(envelope => catalog.Update(envelope, envelope.Subject, entry => entry with { BorrowedBy = envelope.Data.ReaderId }));
```

`Insert` adds an item, `Update` and `Delete` change and remove the item with the given key, and `Upsert` adds an item or changes the existing one, with a function that gets the existing item, or `null`. `UpdateWhere` and `DeleteWhere` change and remove every item that a function matches, and return how many. A change is a function that returns the changed item, such as one that copies a record with `with`, and the view keeps what it returns.

Every item carries a revision of its own, the ID of the last event that changed it. **An event that is not newer than the item it is about is skipped**, so that applying the same event twice changes nothing. That is what the `Outcome` of a change tells: `Added` or `Applied` if it changed the view, `AlreadyApplied` if the item has seen the event already, or a newer one, and `Missing` if there is no item with the key. Neither of the last two is a failure. An event that an upcaster split into several parts carries the ID of the stored event, so for the same ID, a later part counts as newer than an earlier one. A second item with a key that is taken, a change that returns an item with another key, and an envelope whose ID is not a revision throw a `PermanentException`, and leave the view as it was.

*Note that the view runs the functions it is given, such as a change, while it holds its lock. So these functions must not call the view or one of its indexes, which throws an `InvalidOperationException`. To use another item in a change, read it before.*

The view hands out the items it keeps, so a change that writes into an item, for example into a list it holds, reaches every reader of the item, while they read it. A change that replaces what it changes, as `with` does, needs nothing else. For items that a change writes into, hand the view a function that clones an item with `CloneWith`, which it calls before every change of an existing item. `AllAsync` takes the items when it is called, so a query can take its time without holding up the projection. The view holds its items in memory, so it ignores the token.

To find items by a value that several of them may share, such as the reader who borrowed them, add an index with `Index`. It is kept up to date with every change, also when the value of an item changes, and the value of an item may be `null`:

```csharp
var byReader = catalog.Index(entry => entry.BorrowedBy);

var borrowedByJane = await byReader.LookupAsync("jane").ToListAsync();
```

The index also changes and removes every item with a value, with `Update` and `Delete`. Add indexes, and set up `CloneWith`, before the view is used.

### Revisions of Items

To hand the revision of an item to a caller, for example for a precondition of a command that changes it, let the view keep it in the item with `RevisionIn`. The view then sets it on every change:

```csharp
public sealed record CatalogEntry(string Subject, string Title, string? BorrowedBy = null, string? Revision = null);

var catalog = new InMemoryView<string, CatalogEntry>(entry => entry.Subject)
    .RevisionIn((entry, revision) => entry with { Revision = revision });
```

The revision of an item fits `Precondition.OnEventId` only if the item stands for exactly one subject, and the projection applies every event type of that subject to the item. Otherwise, the two drift apart as soon as an event lands in the subject that the view does not apply to the item, and every command with the revision of the item fails with a conflict, until an event changes the item again. For an event type that does not change the item, call `Update` with a change that returns the item as it is, which only moves the revision on. For an item that gathers several subjects, use `Precondition.OnStateRead` instead.

### Reading Your Own Writes

A command writes its events at once, but the projection applies them a moment later. To let a step that builds on what was just written wait for the view, such as one that reads what a command has changed, track the projection with `Projection.Tracking`, which records every event in the given views once the projection has applied it. Then wait with `WaitForWrittenAsync` for the events that the command wrote:

```csharp
var catalogRun = store.StartProjection(Subjects.Tree("/books"), Projection.Tracking(catalogProjection, catalog));

// ...

var writtenEvents = await store.ExecuteAsync(borrowBook, new BorrowBook("42", "jane"));

await catalog.WaitForWrittenAsync(writtenEvents, TimeSpan.FromSeconds(5));
```

The views record an event even when the projection ignores it, since a reader may be waiting for exactly that event. A resumable projection stays resumable. A projection that is transactional as well cannot be tracked, since the revision would be recorded outside of its transactions, so such a projection, like a view in a database, records the revision within its transactions itself.

If the view does not catch up in time, the token is canceled first, or the view cannot be asked, `WaitForWrittenAsync` throws a `NotCaughtUpException`. The events were written in any case, and trying the command again would write them twice. So the exception belongs to no category, and is usually answered as the success that the write is, with the revision of the events, `Revision.Of(writtenEvents)`, for which the caller can wait itself. If the view could not be asked, its exception is the inner exception, which keeps its category, so check for `NotCaughtUpException` first.

A caller that holds a revision waits for it with `WaitForAsync` of `IRevisioned`, and reads how far the view has come with `GetRevisionAsync`. `InMemoryView` implements both.

## Queries

A query describes what someone wants to know. Define it as a record, and answer it with a function that reads a view. To filter, order, page, and transform the items, use the operators of LINQ for `IAsyncEnumerable<T>`, which come with .NET, and turn the items into a list with `ToListAsync`:

```csharp
public sealed record ListBooks(bool OnlyAvailable, int Limit);

public static async Task<List<CatalogEntry>> ListBooksAsync(IView<CatalogEntry> catalog, ListBooks query, CancellationToken cancellationToken)
{
    var entries = catalog.AllAsync(cancellationToken);

    if (query.OnlyAvailable)
    {
        entries = entries.Where(entry => entry.BorrowedBy is null);
    }

    entries = entries.OrderBy(entry => entry.Title);

    if (query.Limit > 0)
    {
        entries = entries.Take(query.Limit);
    }

    return await entries.ToListAsync(cancellationToken);
}
```

The operators read the items only once the result is read, and none of them reads further than it needs, apart from ordering, which reads all items before it hands out the first one, and keeps the order of items that compare as equal. To count the items, call `CountAsync`, and to check whether at least one of them matches, call `AnyAsync`, which stops at the first match. If the view fails while it is read, its exception comes through every operator unchanged, so that it keeps its category.

LINQ's `SingleAsync` throws the same exception whether there is no item or several, and `FirstOrDefaultAsync` cannot tell a first item that is the default value from none, so the kit adds two methods of its own. To get the only item, call `SingleItemAsync`, which throws a `NoItemsException` if there is none, and a `TooManyItemsException` if there are several:

```csharp
public sealed record GetBookByTitle(string Title);

public static Task<CatalogEntry> GetBookByTitleAsync(IView<CatalogEntry> catalog, GetBookByTitle query, CancellationToken cancellationToken) =>
    catalog.AllAsync(cancellationToken)
        .Where(entry => entry.Title == query.Title)
        .SingleItemAsync(cancellationToken);
```

To get the first item, call `FirstItemAsync`, which returns whether there was one, together with the item, which is the default value if there was none:

```csharp
var (isFound, first) = await catalog.AllAsync(cancellationToken)
    .OrderBy(entry => entry.Title)
    .FirstItemAsync(cancellationToken);
```

Both stop reading as soon as they know the answer, and throw an exception of the view only if it comes before that. `FirstItemAsync` reads no further than the first item, so it never sees an exception that comes later. `SingleItemAsync` reads up to the second item, and only knows that an item is the only one once the view has ended, so it also throws an exception that comes after the first item. Neither `NoItemsException` nor `TooManyItemsException` belongs to a category. An application may hand a `NoItemsException` on to a caller, as the answer that there is nothing, so its text names neither the kit nor a sequence, while a `TooManyItemsException` usually means that the query asks for the wrong thing.

*Note that `Where` asks about every item it is handed. To get an item by its key, call `GetAsync` of an `IKeyedView` instead, and to get items by the value of an index, call `LookupAsync` of the index (see [Views](#views)).*

To test a query, call its function with a view that a projection was driven into (see [Testing Views](#testing-views)).

## HTTP

To answer the commands and queries of an application over HTTP with ASP.NET Core, install the package for it:

```shell
dotnet add package ArchitectureKit.AspNetCore
```

### Mapping Errors to Status Codes

Every exception has a matching HTTP status code, which the kit derives from the kind of the exception. To get the status code that matches an exception, call `HttpApi.StatusFor`:

```csharp
using ArchitectureKit.AspNetCore;

var status = HttpApi.StatusFor(exception);
```

It searches the exception and every exception it holds, as its inner exception or as one of the inner exceptions of an `AggregateException`, and checks the kinds in this order:

| Exception | Status code |
|---|---|
| none | `200 OK` |
| `UnauthorizedException` | `401 Unauthorized` |
| `ForbiddenException` | `403 Forbidden` |
| `RequestTooLargeException` | `413 Request Entity Too Large` |
| `UnsupportedMediaTypeException` | `415 Unsupported Media Type` |
| `MalformedRequestException` | `400 Bad Request` |
| `NotFoundException`, `NoItemsException` | `404 Not Found` |
| `DomainException` | `422 Unprocessable Entity` |
| `OutcomeUnknownException` | `500 Internal Server Error` |
| `NotCaughtUpException` | `500 Internal Server Error` |
| `ConflictException` | `409 Conflict` |
| `TransientException` | `503 Service Unavailable` |
| `TimeoutException` | `503 Service Unavailable` |
| `OperationCanceledException` | `499 Client Closed Request` |
| `PermanentException` | `500 Internal Server Error` |
| `NotARevisionException`, `EmptyRangeException` | `400 Bad Request` |
| any other exception | `500 Internal Server Error` |

To answer an exception in a handler, call `HttpApi.RespondErrorAsync`, which writes its status code and a message in the format of the kit, `{"message":"..."}`, and logs what the message leaves out:

```csharp
app.MapPost("/books/{id}/borrow", async (HttpContext httpContext, string id, Store store) =>
{
    try
    {
        await store.ExecuteAsync(borrowBook, new BorrowBook(id, "jane"), httpContext.RequestAborted);
        httpContext.Response.StatusCode = StatusCodes.Status204NoContent;
    }
    catch (Exception exception)
    {
        await HttpApi.RespondErrorAsync(httpContext, exception);
    }
});
```

A failure that the caller can fix, such as a `MalformedRequestException` or a `DomainException`, is answered with the text of the exception that decided the status code, and is not logged. A refusal with `401` or `409` tells the caller what to do, sign in or read again, but its exception may name internals, such as the key a token failed to verify with, or the subject a precondition guarded, so it is answered with a fixed text, `The request is unauthorized.` or `The data has changed since it was read.`, and logged at level `Information`. The same holds for a `NoItemsException`, whose text does not say what was not found, so it is answered with `The requested resource was not found.`, unless the application says itself what was not found, with a `NotFoundException`. Every status code of `500` and above is answered with `An internal server error occurred.`, and logged at level `Error`, together with the exception and its stack. The kit logs with the category `ArchitectureKit.AspNetCore.HttpApi`, and names the method and the route of the request.

*Note that an `OperationCanceledException` means that the caller went away before it got an answer only if `HttpContext.RequestAborted` ended, other than by a timeout of the request. HTTP has no status code for that, so `499` is the one that nginx introduced, and which logs and metrics commonly know. Since nothing failed, it is not logged. Its message is `The request was canceled.`, because the exception may name internals, such as the subject that was read. Any other cancellation, such as one by a timeout of the request or of the application, is a failure of the server, so `RespondErrorAsync` answers it with `503 Service Unavailable`, as it does a `TimeoutException`. `StatusFor` knows no request, so it answers every cancellation with `499`. A `TimeoutException` comes first, since `HttpClient` reports its timeout as a cancellation that holds one.*

*Note that an `OutcomeUnknownException` means that a write may or may not have stored its events. So it comes before a `ConflictException`, a `TransientException`, and the end of the request, and an exception that holds one of them as well is answered with `500 Internal Server Error` all the same: trying again, which `409` and `503` invite, may store the events twice, and `499` is not logged. Its message is `The request may have succeeded, but its outcome is unknown.`, so that the caller does not simply try again, while the exception, which may name internals, such as the subject, is logged at level `Error`.*

*Note that a `NotCaughtUpException` means that a write has succeeded, but that a view did not catch up with it (see [Reading Your Own Writes](#reading-your-own-writes)). Trying again would store the events twice, so it comes right after an `OutcomeUnknownException`, and is answered with `500 Internal Server Error` the same way, also if it holds a `ConflictException`, a `TransientException`, a `PermanentException`, or the end of the request as well, as it does when one of them kept the view from catching up. Its message is `The request succeeded, but its result is not visible yet.`, while the exception is logged at level `Error`. A handler that waits after a command usually answers it with success, though, since the write has succeeded.*

*Note that a `NotARevisionException` means that a value that was handed over is not a revision, such as a bound of `ReadAsync`, the event ID of `Precondition.OnEventId`, a value for `Revision.Compare` or `Revision.Parse`, or the revision a view is to wait for, which usually comes from the request. So it is answered with `400 Bad Request` and its text as the message, like any other mistake in the request. An ID that the server stored or made itself and that is broken is a failure of the server, though, so a `PermanentException` is answered with `500 Internal Server Error`, even if it holds a `NotARevisionException` as well. Both come last, so that an exception that holds another kind as well keeps its status code.*

*Note that an `EmptyRangeException` means that the bounds of `ReadAsync` leave no room for any event, which usually come from the request as well. So it is answered the same way, with `400 Bad Request` and its text as the message, such as `The range is empty, since no event can lie before '0'.`, unless it comes with a `PermanentException` (see [Reading Events](#reading-events)).*

*Note that the message is written with the encoder of the JSON options of the application, which `ConfigureHttpJsonOptions` sets, so that it is escaped as every other answer of the application is. ASP.NET Core escapes no characters that are safe in JSON by default.*

*Note that the status code says nothing about what to tell the caller. If you answer in a format of your own, leave out the text of the exception for `401`, `409`, `499`, and `500` and above, as `RespondErrorAsync` does, since it may name internals, say that nothing was found for a `NoItemsException`, tell the caller for an `OutcomeUnknownException` that the request may have succeeded, and for a `NotCaughtUpException` that it has succeeded, but that its result is not visible yet.*

### Determining Users

To determine who is asking, register a function with `AddHttpApi`, which receives the request and the token of `HttpContext.RequestAborted`, and returns the user, as a type of your own:

```csharp
public sealed record Reader(string Id);
```

```csharp
builder.Services.AddHttpApi<Reader>((httpContext, cancellationToken) =>
{
    if (httpContext.User.Identity?.Name is not { } name)
    {
        throw new UnauthorizedException("The request has no signed-in user.");
    }

    return Task.FromResult(new Reader(name));
});
```

To get the user of a request in a handler, call `HttpApi.UserOfAsync` with that type:

```csharp
app.MapPost("/books/{id}/borrow", async (HttpContext httpContext, string id, Store store) =>
{
    try
    {
        var reader = await HttpApi.UserOfAsync<Reader>(httpContext);

        await store.ExecuteAsync(borrowBook, new BorrowBook(id, reader.Id), httpContext.RequestAborted);
        httpContext.Response.StatusCode = StatusCodes.Status204NoContent;
    }
    catch (Exception exception)
    {
        await HttpApi.RespondErrorAsync(httpContext, exception);
    }
});
```

The function throws an `UnauthorizedException` for a caller that it cannot determine, which is answered with `401 Unauthorized`. Any other exception keeps its status code: if the session store is down, for example, the function says so with a `TransientException`, which is answered with `503 Service Unavailable`, rather than sending the caller off to sign in again. An exception without a status code of its own is a programming error, which is answered with `500 Internal Server Error`. `UserOfAsync` hands on the exception of the function as it is.

For an application without users, register the HTTP API with `AddPublicHttpApi` instead, which serves every request, and for which `UserOfAsync<NoUser>` returns `NoUser`:

```csharp
builder.Services.AddPublicHttpApi();
```

*Note that there is at most one function per user type, since a second one would silently take the place of the first. So registering another one throws an `InvalidOperationException`, and so does `UserOfAsync` for a type without one. Two ways of determining a user are two user types.*

*Note that an `OutcomeUnknownException` or a `NotCaughtUpException` that the function throws is answered with `500 Internal Server Error` and `An internal server error occurred.`, rather than with a text that says that the request may have succeeded, or that it has, since nothing has run yet.*

### Reading Bodies

To read the body of a request, call `HttpApi.BodyOfAsync` with the type to decode it into:

```csharp
public sealed record AcquireBookRequest(string Title, string Author, string Isbn);
```

```csharp
var request = await HttpApi.BodyOfAsync<AcquireBookRequest>(httpContext);
```

The request has to say that its body is `application/json`, or else it is an `UnsupportedMediaTypeException`, which is answered with `415 Unsupported Media Type`. A form in a browser cannot send JSON, so requiring it keeps another site from sending a request without asking the server first, whatever the application uses to authenticate. A body of more than `HttpApi.MaxRequestBody` bytes, which is 1 MiB, is a `RequestTooLargeException`, which is answered with `413 Request Entity Too Large`. A lower limit of the server, such as one that Kestrel or the `RequestSizeLimit` of an endpoint sets, applies as well, while a higher one does not lift this one.

The body is decoded with the JSON options of the application, which `ConfigureHttpJsonOptions` sets, so that names, converters, and enums are the same as everywhere else in the application. But it is decoded strictly, whatever the options say:

- A field that the type does not have is refused, unless the type takes unknown fields on purpose, with `[JsonExtensionData]`.
- A field that occurs twice is refused, also in another case, if the options match names regardless of case.
- A field takes `null` only if its type does, by the annotations of nullable reference types, and so does an item of a list, or a value of a dictionary, as the type of its field says, such as `List<string>` or `List<string?>`. A body of `null` is refused, unless its type takes any JSON, such as `JsonElement` or `object`.
- An argument of a constructor without a default value, a `required` member, and the discriminator of an abstract type with `[JsonPolymorphic]` have to be there, while anything else that is missing keeps its default value. The discriminator may come anywhere in its object, since the members of an object have no order in JSON.
- A number has to be written as a number, not as a string.
- Comments, a comma after the last item, and anything but whitespace after the value are refused, and so is an empty body.

A body that does not fit is a `MalformedRequestException`, which is answered with `400 Bad Request`, and whose message says what does not fit, such as `The field 'quantity' must be a number.`, `The field 'delivery.address' is missing.`, or `The field 'publisher' is unknown.`. A field is named by the names in its path, joined by dots, with the index of an item as a name of its own, such as `items.0.bookId`. The `JsonException` of a converter of the application keeps its text, while any other exception of a converter, such as a `FormatException`, is a programming error, which is answered with `500 Internal Server Error`.

*Note that the annotations of the items of a field are read by reflection, which an application that is trimmed, such as one for Native AOT, turns off by default. Then, and for the type of the body itself, which has no annotations, an item takes `null`, as it does in System.Text.Json.*

For a command or a query that takes no body, since everything it needs comes from the path, a header, or the user, such as `POST /books/{id}/return`, read the body as `NoBody`:

```csharp
await HttpApi.BodyOfAsync<NoBody>(httpContext);
```

Such a request requires no Content-Type, and its body has to be empty, or `{}`, which a caller may send out of habit. Any other body is a `MalformedRequestException`. A request without a body cannot rely on JSON to keep other sites out, so it is checked first where it comes from. A request that a browser sends from another origin, which `Sec-Fetch-Site` says, or without it, an `Origin` whose host differs from `Host`, is a `ForbiddenException`, which is answered with `403 Forbidden`, before its body is looked at. A request from the same origin passes, and so does one without these headers, such as one of curl or of another server, and one with `GET`, `HEAD`, or `OPTIONS`, since these methods must not change anything.

*Note that a browser frontend on another origin than the API cannot send a request without a body for now. Behind a proxy, the host is the one that `UseForwardedHeaders` of the application sets.*

### Handling Commands

To answer a command over HTTP, map it with `MapCommand`, with the method and the route pattern of the command, a function that turns the request, its body, and its user into the command, and the decider of the command:

```csharp
app.MapCommand(
    "POST",
    "/books/{id}/borrow",
    (HttpContext httpContext, NoBody _, Reader reader) =>
        new BorrowBook(httpContext.Request.RouteValues["id"]?.ToString() ?? "", reader.Id),
    borrowBook);
```

For every request, the endpoint determines the user, as `HttpApi.UserOfAsync` does, and reads the body into the type of the second parameter, as `HttpApi.BodyOfAsync` does, in this order, so that a caller who is not allowed in learns nothing about the body. Then it turns both into the command, and executes it with the `Store` that `AddArchitectureKit` registers. It answers with `200 OK` and the revision of the write, which is the highest ID among the events that the command wrote, and which a reader hands on to see the write in a view (see [Reading Your Own Writes](#reading-your-own-writes)):

```json
{"revision":"42"}
```

A command that wrote no events is answered with an empty revision. A failure is answered as by `HttpApi.RespondErrorAsync`, with its status code and a message in the format of the kit. An exception of the function that turns the request into a command keeps its status code, so it throws a `MalformedRequestException` for a request that does not fit, or a `NotFoundException` for something that it looked up in vain, while any other exception is a programming error, which is answered with `500 Internal Server Error`. The function may be asynchronous as well, such as one that asks a service for an ID, and then gets the token of `HttpContext.RequestAborted`.

The method has to be one that may change something, such as `POST`, `PUT`, `PATCH`, `DELETE`, or one of your own. A request with `GET`, `HEAD`, `OPTIONS`, or `QUERY` must not change anything, and may be sent by a cache, a crawler, or a browser on its own, so `MapCommand` refuses these methods, whatever their case, with an `ArgumentException`. It returns the builder of the endpoint, so that the endpoint can be named, authorized, or described further, as any other endpoint.

To add fields to the answer, next to the revision, such as an ID that the command made up, pass a function that receives the command and the events that it wrote, once the command succeeded:

```csharp
public sealed record AcquireBook(string BookId, string Title, string Author, string Isbn) : ICommand
{
    public string Subject => $"/books/{BookId}";

    public IReadOnlyList<Precondition> Preconditions => [Precondition.OnPristineSubject(Subject)];
}

var acquireBook = Decider.For(bookState, (AcquireBook command, Book _) =>
    [new BookAcquired(command.Title, command.Author, command.Isbn)]);
```

```csharp
app.MapCommand(
    "POST",
    "/books",
    (HttpContext httpContext, AcquireBookRequest request, Reader _) =>
        new AcquireBook(Guid.NewGuid().ToString(), request.Title, request.Author, request.Isbn),
    acquireBook,
    handled => new { id = handled.Command.BookId });
```

```json
{"revision":"43","id":"0b5f6e42-7c1d-4f2e-9a43-3d8e1c2b7a90"}
```

The fields are encoded with the JSON options of the application, which `ConfigureHttpJsonOptions` sets, and come after the revision, in the order of their encoding. They have to be a JSON object without a key `revision`, which the kit adds itself, or `null` for none. Fields that cannot be used, such as a list, or a value that cannot be encoded, are a programming error, which is answered with `500 Internal Server Error`. The function may be asynchronous as well, such as one that reads the fields from a view, and then gets the token of `HttpContext.RequestAborted`.

*Note that the command has succeeded once the function for the fields is called. So if it throws an exception with a status code of its own, such as a `TransientException`, the command is answered with `200 OK` and the revision alone, so that the caller does not simply try again, while the exception is logged at level `Error`. Any other exception is a programming error, which is answered with `500 Internal Server Error`.*

*Note that `MapCommand` throws an `InvalidOperationException` if no function determines a user of its type, with `AddHttpApi`, or with `AddPublicHttpApi` for `NoUser`, since every request would fail. An application without a store, though, such as one whose commands all run elsewhere, or a test of its queries, starts all the same, and only a command fails, which is answered with `500 Internal Server Error`, and logged together with the missing store.*

To handle a command in a handler of your own, such as one that answers in a format of its own, call `HttpApi.HandleAsync`, which does what `MapCommand` does before it answers, and returns the command together with the events that it wrote. Answer it with `HttpApi.RespondAsync`, and a failure with `HttpApi.RespondErrorAsync`:

```csharp
app.MapPost("/books/{id}/borrow", async (HttpContext httpContext) =>
{
    try
    {
        var handled = await HttpApi.HandleAsync(
            httpContext,
            (HttpContext context, NoBody _, Reader reader) =>
                new BorrowBook(context.Request.RouteValues["id"]?.ToString() ?? "", reader.Id),
            borrowBook);

        await HttpApi.RespondAsync(httpContext, handled.Events);
    }
    catch (Exception exception)
    {
        await HttpApi.RespondErrorAsync(httpContext, exception);
    }
});
```

`HandleAsync` hands on a failure as it is. If the failure came after the request was turned into a command, `Handled.TryGetCommand` gets the command from it, also if the application wrapped the failure, so that the handler can say what it tried to do:

```csharp
if (Handled.TryGetCommand<BorrowBook>(exception, out var command))
{
    logger.LogWarning(exception, "Borrowing the book {BookId} failed.", command.BookId);
}
```

## Testing

To test deciders and projections without a database, and to start a database for the tests that need one, install the testing package:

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

### Testing Projections

To test a projection without a database, hand it the stored events with `ProjectAsync`, one after another:

```csharp
[Fact]
public async Task ProjectsTheCatalog()
{
    var titles = new Dictionary<string, string>();
    var catalogProjection = new TypedProjection()
        .On<BookAcquired>(envelope => titles[envelope.Subject] = envelope.Data.Title);

    await catalogProjection.ProjectAsync(
        Stored.Events("/books/42", new BookAcquired("2001 – A Space Odyssey", "Arthur C. Clarke", "978-0756906788")));

    Assert.Equal("2001 – A Space Odyssey", titles["/books/42"]);
}
```

The events are handed over as they are, so that the upcasters of a typed projection run as they do in production, but they are not verified, and no checkpoint is saved. For a transactional projection, `ProjectTransactionalAsync` applies the events within one transaction, as catching up does for a batch, and commits it with the ID of the last event. If the projection fails to apply an event, the test fails with an `ExpectationFailedException` that names the event by its ID.

### Testing Views

To check the view that a projection was driven into, read its items with `ReadItemsAsync`, or expect exactly the given items, in this order, with `ExpectItemsAsync`. With the catalog of [Views](#views):

```csharp
await catalogProjection.ProjectAsync(
    Stored.Events("/books/42", new BookAcquired("2001 – A Space Odyssey", "Arthur C. Clarke", "978-0756906788"), new BookBorrowed("jane")));

await catalog.ExpectItemsAsync(new CatalogEntry("/books/42", "2001 – A Space Odyssey", "jane"));
```

`ExpectItemsAsync` compares the items by what they hold, since a record compares a list or a dictionary it holds by reference. If the view holds other items, or the same in another order, or fails while it is read, the test fails with an `ExpectationFailedException`.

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
