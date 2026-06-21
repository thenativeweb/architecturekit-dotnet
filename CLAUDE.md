# CLAUDE.md

EventSourcingKit is a lightweight event sourcing library for .NET, built on top of EventSourcingDB and Microsoft's dependency injection. It stays deliberately unopinionated: it assumes EventSourcingDB as the event store and DI for wiring, but leaves CQRS, DDD and projection persistence to the consuming application.

## Workflow

- Lint and test with `make qa` (`dotnet format --verify-no-changes`, then `dotnet test`); auto-format with `make format`.
- Build the NuGet package with `make build` (`dotnet pack`); the version is taken from the git tag.
- Tests use Testcontainers to spin up a real EventSourcingDB, so Docker must be running. Each test gets its own fresh container, so its database starts pristine.
- The library enforces `ConfigureAwait(false)` on every awaited task (CA2007 is treated as an error).
- Documentation lives under `documentation/` (mkdocs-material); preview it with `make dev-documentation`.

## Layout

Everything is under `src/`, with central package versions in `Directory.Packages.props` and namespace boundaries enforced by NsDepCop (`config.nsdepcop`):

- `EventSourcingKit/` – the library.
- `EventSourcingKit.Utils/` – shared test utilities, including the Testcontainers setup.
- `EventSourcingKit.Tests/` – the library's tests.
- `EventSourcingKit.Examples.RestMediatrPostgres/` and `EventSourcingKit.Examples.GraphQlMassTransitMongo/` (each with a matching `.Tests` project) – runnable examples integrating with common stacks.

## Conventions

Use kebab-case branches, never commit directly to `main`, and follow Conventional Commits limited to `feat`, `fix` and `chore`. More detailed rules live in `.claude/rules/`.
