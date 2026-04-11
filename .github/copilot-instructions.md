# Copilot Instructions

## What this project is

Pulse is a .NET library that wraps [EventSourcingDb](https://github.com/thenativeweb/eventsourcingdb) to provide event sourcing patterns (event storage, observation, replaying, projecting) for apps using Microsoft DI.

## Build, test, and lint commands

```bash
make qa          # format check + full test suite
make test        # run all tests
make analyze     # verify formatting (dotnet format --verify-no-changes)
make format      # auto-fix formatting
make build       # pack NuGet package (reads version from git tag)
```

Run a single test by name:
```bash
dotnet test src/Pulse.sln --framework net9.0 --filter "FullyQualifiedName~ProjectionsTests"
```

Tests require Docker (Testcontainers spins up an EventSourcingDb container automatically).

## Architecture

```
src/
  Pulse/              # Core library (the NuGet package)
    Store/            # IEventStore + EventStore (reads/writes to EventSourcingDb)
    Observing/        # EventStoreObserver (background loop: observe → project → publish → checkpoint)
    Replaying/        # Reducers + IEventStore.Replay* for write-side state reconstruction
    Projecting/       # Reducers + Projector<T> for read-side projections
    Publishing/       # IEventPublisher (called after all projectors succeed)
    Defaults/         # InMemoryCheckpointStore, InMemoryProjectionRepository
  Pulse.Utils/        # Shared test helpers, Testcontainers wrappers
  Pulse.Tests/        # Integration tests against a live EventSourcingDb container
  Pulse.Examples.*    # Example apps (REST+MediatR+Postgres, GraphQL+MassTransit+Mongo)
```

**Observer loop** (`EventStoreObserver`): a singleton that observes all events from `/` with exponential-backoff retry. For each event it: runs all `IProjector` implementations → runs `IEventPublisher` (if registered) → saves checkpoint. The observer must be started explicitly via `IEventStoreObserver.Start()` (it's not auto-started by the hosted service unless you call it).

**Write-side replaying** uses `Pulse.Replaying` reducers + `IEventStore.ReplayToCurrentState<TState>()`.

**Read-side projecting** uses `Pulse.Projecting` reducers + `IProjectionDataStore<TProjection, TId>` (bring your own persistence).

## Key conventions

### Event data classes

Every event data class must implement `IEventData` and carry `[EventType]`:

```csharp
[EventType("de.pulse.tests.book-registered.v1")]
public record BookRegisteredEventV1(Guid BookId, string Title, string Author) : IEventData;
```

Event type strings follow reverse-domain dot-notation with a `vN` version suffix.

### Reducers: Replaying vs Projecting

There are **two separate reducer namespaces** — use the right one:

| Namespace | Used for | Base type |
|---|---|---|
| `Pulse.Replaying` | Write-side state | `State<TId>` |
| `Pulse.Projecting` | Read-side projections | `Projection<TId>` |

In `Pulse.Replaying`, reducer interfaces:
- `ICreatingReducer<TState, TId, TEvent>` — creates a new state instance
- `IUpdatingReducer<TState, TId, TEvent>` — updates an existing state
- `IUpsertReducer<TState, TEvent>` — creates-or-updates cross-subject state (no `TId`)

In `Pulse.Projecting`, the same three exist plus `IAsync*` variants (`IAsyncCreatingReducer`, `IAsyncUpdatingReducer`, `IAsyncUpsertReducer`) for reducers that need async work. `IUpdatingReducer` and `IUpsertReducer` require implementing `GetId(event)`. Returning `null` from an updating reducer represents deletion.

Reducers are **auto-discovered and registered** — just implement the interface in an assembly passed to `AddPulse()`.

### DI registration

```csharp
services.AddPulse(configuration, [typeof(SomeEvent).Assembly])
    .AddProjection<TProjection, TId, TDataStore, TInterface>()
    .AddProjector<TCustomProjector>()         // for hand-written IProjector
    .AddCheckpointStore<TCheckpointStore>();  // replaces default in-memory store
```

`PulseOptions` are bound from `appsettings.json` under `"Pulse":` — `Source` is required.

### Subject format

`Subject` is a `/`-separated hierarchical path, always starting with `/`:

```csharp
new Subject($"/books/{bookId}")
// Parse a level back out:
@event.Subject.GuidFromLevel(1)   // index 0 = first segment after root
```

In tests, `SubjectPrefix` is set to a per-test GUID to isolate data across test runs.

### Dependency rules (NsDepCop)

The solution enforces namespace dependency rules via NsDepCop (`config.nsdepcop`). The key architectural constraint:
- `*.Domain.WriteModel.*` cannot depend on `*.Domain.ReadModel.*`
- `*.Domain.ReadModel.*` can only access `*.Domain.WriteModel.?.Events.*` (not commands or state)

Violations are caught at build/format time.

### Testing patterns

Tests use **xUnit v3** with `Xunit.Microsoft.DependencyInjection` — test classes inherit `TestBed<Fixture>`, which wires up the full DI container against a real EventSourcingDb Testcontainer.

**FluentAssertions** is the assertion library.

To wait for async projections in tests, use `fixture.WaitForProjections(expectedEventId, testOutputHelper)` which polls the checkpoint store.

Central package versions are in `src/Directory.Packages.props` — add new packages there, not in individual `.csproj` files.
