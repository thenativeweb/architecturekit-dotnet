# Connecting to EventSourcingDB

EventSourcingKit talks to EventSourcingDB through a client you register separately, with **`AddEventSourcingDb`**. This is where you configure **which** database to use and **how** to authenticate, kept apart from EventSourcingKit's own options.

## Registering the client

Call `AddEventSourcingDb` **before** `AddEventSourcingKit`, because the event store depends on the client:

```csharp
using EventSourcingDb.DependencyInjection;

builder.Services.AddEventSourcingDb(builder.Configuration);
```

The client reads its configuration from the **`EventSourcingDb`** section:

```json
{
  "EventSourcingDb": {
    "BaseUrl": "http://localhost:3000",
    "ApiToken": "secret"
  }
}
```

Both settings are **required**:

| Option | Type | Purpose |
| --- | --- | --- |
| **`BaseUrl`** | `string` | The base URL of your EventSourcingDB instance, for example `http://localhost:3000`. |
| **`ApiToken`** | `string` | The API token EventSourcingDB was started with, sent with every request. |

These are exactly the values you chose when **[running EventSourcingDB](/getting-started/running-eventsourcingdb.md)**.

## Configuring in code

Like EventSourcingKit, the client accepts an optional delegate to adjust the options after binding, which is handy for resolving secrets at runtime:

```csharp
builder.Services.AddEventSourcingDb(
    builder.Configuration,
    options => options.ApiToken = ResolveToken()
);
```

## For more information

- **[Running EventSourcingDB](/getting-started/running-eventsourcingdb.md)** explains where the base URL and token come from.
- **[Options](/configuration/options.md)** documents EventSourcingKit's own settings.
- The **[EventSourcingDB documentation](https://docs.eventsourcingdb.io/)** covers the database and its client in full.
