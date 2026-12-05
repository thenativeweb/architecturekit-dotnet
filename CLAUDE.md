# CLAUDE.md

ArchitectureKit provides building blocks for DDD-based applications with CQRS and event sourcing in .NET, on top of EventSourcingDB. It covers both sides of an event-sourced application: commands, events, and the state to decide on for writing, and projections, views, and queries for reading. Its concepts and names are those of ArchitectureKit, while wiring, runtime behavior, and messages follow the conventions of .NET.

## Workflow

- Lint and test with `make qa`; auto-format with `make format`.
- Build the NuGet packages with `make build` (`dotnet pack`); the version is taken from the git tag.
- The packages target .NET 10 and .NET 11. CI runs the QA against both the `latest` and the `preview` image of EventSourcingDB, passed in as `EVENTSOURCINGDB_IMAGE_TAG`.
- The library enforces `ConfigureAwait(false)` on every awaited task (CA2007 is treated as an error).

## Layout

Everything is under `src/`:

- `ArchitectureKit/` – the core package.
- `ArchitectureKit.Tests/` – the tests of the core package, which share one EventSourcingDB started through Testcontainers.

## Conventions

Use kebab-case branches, never commit directly to `main`, and follow Conventional Commits limited to `feat`, `fix` and `chore`. Until version 1.0, a breaking change is released as `feat` without `!` and without a `BREAKING CHANGE` footer, since either one would make the next version 1.0.0. More detailed rules live in `.claude/rules/`.
