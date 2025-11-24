using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Pulse.Annotations;
                using var reader = new StreamReader(stream);
                using var stream = schemaResource.Key.GetManifestResourceStream(schema);
                var json = reader.ReadToEnd();
                var doc = JsonDocument.Parse(json);
                var element = doc.RootElement;

                var eventTypeName = schema.Split('.')[^3];

                schemas.Add(eventTypeName, element);
            }
        }

        Dictionary<string, DiscoveredEvent> events = new();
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
