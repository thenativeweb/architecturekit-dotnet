# CLAUDE.md

ArchitectureKit provides building blocks for DDD-based applications with CQRS and event sourcing in .NET, on top of EventSourcingDB. It covers both sides of an event-sourced application: commands, events, and the state to decide on for writing, and projections, views, and queries for reading. Its concepts and names are those of ArchitectureKit, while wiring, runtime behavior, and messages follow the conventions of .NET.

## Workflow

- Lint and test with `make qa`; auto-format with `make format`.
- Build the NuGet packages with `make build` (`dotnet pack`); the version is taken from the git tag.
- Every pack validates the packages against their newest release on NuGet, the newest tag before the commit, parameter names included (see `src/ValidateThePackages.props` and the `Makefile`), so `make qa` packs them as well, and a change that breaks an application fails it; a commit without a tag is packed as that version, and a clone without the tags is not packed at all.
- The packages target .NET 10 and .NET 11. CI runs the QA against both the `latest` and the `preview` image of EventSourcingDB, passed in as `EVENTSOURCINGDB_IMAGE_TAG`.
- The library enforces `ConfigureAwait(false)` on every awaited task (CA2007 is treated as an error).

## Layout

Everything is under `src/`:

- `ArchitectureKit/` – the core package.
- `ArchitectureKit.Testing/` – the testing package: given-when-then for deciders, stored events and envelopes, projections driven without a database, and an EventSourcingDB in a container. It sees the internals of the core package, so that it checks and encodes events exactly as the store does.
- `ArchitectureKit.AspNetCore/` – the HTTP package: commands and queries answered over HTTP with ASP.NET Core, and failures answered with the status codes they stand for, in the format of the kit.
- `ArchitectureKit.Tests/` – the tests of all packages, which share one EventSourcingDB started through Testcontainers, apart from the tests of `TestDatabase`, which start databases of their own. The tests of a transactional projection against a real database share one PostgreSQL, also started through Testcontainers. The tests of the HTTP package call its building blocks with a request built without a server (see `Exchange`), or send requests through the `TestServer` of ASP.NET Core.

## Conventions

Use kebab-case branches, never commit directly to `main`, and follow Conventional Commits limited to `feat`, `fix` and `chore`. Until version 1.0, a breaking change is released as `feat` without `!` and without a `BREAKING CHANGE` footer, since either one would make the next version 1.0.0. More detailed rules live in `.claude/rules/`.
