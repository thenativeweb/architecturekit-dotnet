using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Pulse.Store;

internal class EventSchemaRegistrar(
  ILogger<EventSchemaRegistrar> logger,
  IEventDiscovery eventDiscovery,
  IEventStore eventStore,
  IOptions<PulseOptions> options
) : IEventSchemaRegistrar
{
  private readonly PulseOptions _options = options.Value;

  public async Task RegisterEventSchemasIfApplicable(CancellationToken cancellationToken = default)
  {
    logger.LogDebug("Starting event schema registration.");

    if (_options.RequireSchemasForAllEvents)
    {
      var typesWithoutSchema = eventDiscovery.EventTypes
        .Where(t => t.Value.Schema is null)
        .Select(t => t.Key)
        .ToList();
      if (typesWithoutSchema.Any())
      {
        throw new Exception(
          $"Did not find schemas for event types: {string.Join(", ", typesWithoutSchema)}. " +
          $"All event types must have schemas according to {nameof(PulseOptions.RequireSchemasForAllEvents)} setting."
        );
      }
    }

    var eventTypes = await eventStore.GetEventTypes(cancellationToken).ToListAsync(cancellationToken);

    if (eventTypes.Any(t => t.EventDataType is null))
    {
      logger.LogWarning("The event store has events that do not originate from this application.");
    }

    if (!_options.AutoRegisterEventSchemas)
    {
      return;
    }

    var eventTypeLookup = eventTypes.ToDictionary(t => t.Type);

    var typesWithSchema = eventDiscovery.EventTypes
      .Where(t => t.Value.Schema is not null);
    
    foreach (var eventType in typesWithSchema)
    {
      if (!eventTypeLookup.ContainsKey(eventType.Key))
      {
        throw new NotImplementedException();

        // await eventStore.RegisterEventSchema(eventType.Key, eventType.Value.Schema, cancellationToken);
      }
    }
  }
}
