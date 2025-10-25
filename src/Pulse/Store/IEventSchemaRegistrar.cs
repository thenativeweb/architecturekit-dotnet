namespace Pulse.Store;

public interface IEventSchemaRegistrar
{
  Task RegisterEventSchemasIfApplicable(CancellationToken cancellationToken = default);
}
