# EventSourcingKit

Welcome to the documentation for **EventSourcingKit** – a lightweight Event Sourcing library for .NET, built on top of EventSourcingDB and Microsoft's dependency injection.

EventSourcingKit lets you store, replay, and project events with minimal ceremony, while staying unopinionated about the rest of your architecture: you bring your own command handling, projection storage, and messaging.

!!! note "New to Event Sourcing or EventSourcingDB?"

    EventSourcingKit builds on **EventSourcingDB**. For Event Sourcing concepts and the database itself, see the **[EventSourcingDB documentation](https://docs.eventsourcingdb.io/)**.

## Getting Started

- **[Installation](getting-started/installation.md)** – add the NuGet packages.
- **[Running EventSourcingDB](getting-started/running-eventsourcingdb.md)** – start the database you build on.
- **[Defining Events](getting-started/defining-events.md)** – model your domain events.

## Explore

- **[Features](features/event-types-and-discovery.md)** – the library's capabilities in depth.
- **[Configuration](configuration/options.md)** – the available options and how to connect.
- **[Integration](integration/command-handling-with-mediatr.md)** – wiring into **[MediatR](https://mediatr.io/)**, **[MassTransit](https://masstransit.io/)**, projection stores, and APIs.

## Licensing

EventSourcingKit is **open source**, released under the **MIT License**. You are free to use it in both open source and commercial projects, at no cost.

Keep in mind that **EventSourcingDB**, which EventSourcingKit builds on, has its own licensing model. See the **[EventSourcingDB licensing details](https://docs.eventsourcingdb.io/about-eventsourcingdb/licensing/)** before you go to production.

## Need Support?

EventSourcingKit is built and maintained by **[the native web](https://www.thenativeweb.io/)**. If you or your team need help designing, integrating, or scaling your event-sourced system, we're happy to assist. Just reach out to **[hello@thenativeweb.io](mailto:hello@thenativeweb.io)**.
