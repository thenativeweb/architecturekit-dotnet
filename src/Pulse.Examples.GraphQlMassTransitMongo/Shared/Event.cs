using Pulse.Annotations;

namespace Pulse.Examples.GraphQlMassTransitMongo.Shared;

/// <summary>
///   This can take any additional properties needed in the application context
/// </summary>
public record IntegrationEvent<T> where T : class, IEventData
{
    public required Event<T> Event { get; init; }
}
