using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Pulse.Store;

internal record DiscoveredEvent(
    Type Type,
    JsonElement? Schema
);

internal class EventDiscovery : IEventDiscovery
{
    private static readonly Type EventDataType = typeof(IEventData);
    private const string JsonSchemaResourceSuffix = ".schema.json";

    public IReadOnlyDictionary<string, DiscoveredEvent> EventTypes { get; }

    public EventDiscovery(
        ILogger<EventDiscovery> logger,
        IReadOnlyCollection<Assembly> assemblies
    )
    {
        var eventTypes = assemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => EventDataType.IsAssignableFrom(t) && t != EventDataType &&
                        t is { IsClass: true, IsAbstract: false }
            )
            .ToDictionary(EventTypeHelper.GetTypeFor);

        var jsonSchemaResources = assemblies
            .GroupBy(
                a => a,
                a => a.GetManifestResourceNames()
                    .Where(r => r.EndsWith(JsonSchemaResourceSuffix, StringComparison.OrdinalIgnoreCase))
            );

        var schemas = new Dictionary<string, JsonElement>();
        var schemaSources = new Dictionary<string, string>();
        foreach (var schemaResource in jsonSchemaResources)
        {
            foreach (var schema in schemaResource.SelectMany(g => g))
            {
                using var stream = schemaResource.Key.GetManifestResourceStream(schema);
                if (stream is null)
                {
                    throw new InvalidOperationException(
                        $"Schema resource '{schema}' could not be loaded from assembly '{schemaResource.Key.FullName}'."
                    );
                }

                using var reader = new StreamReader(stream);
                var json = reader.ReadToEnd();
                var doc = JsonDocument.Parse(json);
                var element = doc.RootElement;

                var segments = schema.Split('.');
                if (segments.Length < 3)
                {
                    throw new InvalidOperationException(
                        $"Schema resource name '{schema}' does not follow the expected '<EventType>.schema.json' convention."
                    );
                }

                var eventTypeName = segments[^3];

                if (!schemas.TryAdd(eventTypeName, element))
                {
                    throw new InvalidOperationException(
                        $"Duplicate schema for event type '{eventTypeName}': '{schemaSources[eventTypeName]}' and '{schema}'."
                    );
                }

                schemaSources[eventTypeName] = schema;
            }
        }

        Dictionary<string, DiscoveredEvent> events = [];
        foreach (var eventType in eventTypes)
        {
            var schemaDiscovered = schemas.TryGetValue(eventType.Value.Name, out var schema);

            logger.LogDebug("Discovered event {EventType}, has schema {HasSchema}", eventType.Key, schemaDiscovered);

            var discoveredEvent = new DiscoveredEvent(
                eventType.Value,
                schemaDiscovered ? schema : null
            );
            events.Add(eventType.Key, discoveredEvent);
            if (schemaDiscovered)
            {
                schemas.Remove(eventType.Value.Name);
            }
        }

        EventTypes = events.AsReadOnly();

        foreach (var unusedSchema in schemas)
        {
            logger.LogWarning("Found schema for unknown event type {EventType}", unusedSchema.Key);
        }
    }
}

