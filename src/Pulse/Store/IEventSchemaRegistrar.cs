namespace Pulse.Store;

public interface IEventSchemaRegistrar
{
  public Task RegisterEventSchemasIfApplicable(CancellationToken cancellationToken = default);
}
