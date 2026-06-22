# EventSourcingKit

EventSourcingKit is a lightweight Event Sourcing library for .NET, built on top of EventSourcingDB.

It lets you store, replay, and project events with minimal ceremony, while staying unopinionated about the rest of your architecture. EventSourcingKit assumes EventSourcingDB as the event store and Microsoft's dependency injection for wiring, and leaves CQRS, Domain-Driven Design, command handling, projection storage, and messaging to your application.

## Documentation

The full documentation is hosted at **[www.eventsourcingkit.net](https://www.eventsourcingkit.net/)**. It covers getting started, the library's features, configuration, and integration with common stacks.

For Event Sourcing concepts and the database EventSourcingKit builds on, see the **[EventSourcingDB documentation](https://docs.eventsourcingdb.io/)**.

## Installation

EventSourcingKit is distributed as a NuGet package, alongside the EventSourcingDB client:

```shell
dotnet add package EventSourcingDb
dotnet add package EventSourcingKit
```

See the **[getting started guide](https://www.eventsourcingkit.net/getting-started/installation/)** for the next steps.

## License

EventSourcingKit is licensed under the [MIT License](LICENSE.md).
