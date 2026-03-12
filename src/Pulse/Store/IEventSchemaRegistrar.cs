namespace Pulse.Store;

internal interface IEventSchemaRegistrar
{
    public Task RegisterEventSchemasIfApplicable(CancellationToken cancellationToken);
}

