using MediatR;

namespace Pulse.Examples.RestMediatrPostgres.Shared;

/// <summary>
///   This can take any additional properties needed in the application context
/// </summary>
public record IntegrationEvent<T> : INotification where T : class, IEventData
{
    public required Event<T> Event { get; init; }
}

