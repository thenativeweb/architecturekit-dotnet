using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EventSourcingKit.Store;

internal class EventSchemaRegistrar(
    ILogger<EventSchemaRegistrar> logger,
    IEventDiscovery eventDiscovery,
    IEventStore eventStore,
    IOptions<EventSourcingKitOptions> options
) : IEventSchemaRegistrar
{
    private readonly EventSourcingKitOptions _options = options.Value;

    public async Task RegisterEventSchemasIfApplicable(CancellationToken cancellationToken = default)
    {
        logger.LogDebug("Starting event schema registration.");

        if (_options.RequireSchemasForAllEvents)
        {
            var typesWithoutSchema = eventDiscovery.EventTypes
                .Where(t => t.Value.Schema is null)
                .Select(t => t.Key)
                .ToList();
            if (typesWithoutSchema.Count > 0)
            {
                throw new Exception(
                    $"Did not find schemas for event types: {string.Join(", ", typesWithoutSchema)}. " +
                    $"All event types must have schemas according to {nameof(EventSourcingKitOptions.RequireSchemasForAllEvents)} setting."
                );
            }
        }

        var eventTypes = await eventStore.GetEventTypes(cancellationToken)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var unknownEventTypes = eventTypes
            .Where(t => t.EventDataType is null)
            .Select(t => t.Type)
            .ToList();
        if (unknownEventTypes.Count > 0)
        {
            if (_options.RequireEvents)
            {
                throw new Exception(
                    $"The event store has events not annotated in the code: {string.Join(", ", unknownEventTypes)} " +
                    $"According to {nameof(EventSourcingKitOptions.RequireEvents)} setting, all events must be annotated in the code."
                );
            }

            logger.LogInformation("The event store has events that do not originate from this application.");
        }

        if (!_options.AutoRegisterEventSchemas)
        {
            return;
        }

        var eventTypeLookup = eventTypes.ToDictionary(t => t.Type);

        var typesWithSchema = eventDiscovery.EventTypes
            .Where(t => t.Value.Schema is not null)
            .ToList();

        foreach (var eventType in typesWithSchema)
        {
            if (!eventTypeLookup.ContainsKey(eventType.Key) && eventType.Value.Schema is not null)
            {
                await eventStore.RegisterEventSchema(eventType.Key, eventType.Value.Schema.Value, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        logger.LogDebug("Registered schemas for {Count} event types.", typesWithSchema.Count);
    }
}

