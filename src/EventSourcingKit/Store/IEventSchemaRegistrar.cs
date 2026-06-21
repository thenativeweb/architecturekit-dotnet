namespace EventSourcingKit.Store;

internal interface IEventSchemaRegistrar
{
    public Task RegisterEventSchemasIfApplicable(CancellationToken cancellationToken);
}

