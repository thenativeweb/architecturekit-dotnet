using Pulse.Annotations;
using Pulse.Examples.GraphQlMassTransitMongo.Domain.WriteModel.User.Events;

namespace Pulse.Examples.GraphQlMassTransitMongo.Domain.WriteModel.User.State;

/// <summary>
///   This model could be used on the writing (or command) side to protect invariants.
/// </summary>
public record UserState : IReplayable<UserState>
{
    public Guid Id { get; private init; }
    public string Name { get; private init; } = null!;
    public string Email { get; private init; } = null!;

    public UserState Apply(IEventData @event)
    {
        return @event switch
        {
            UserSignedUpEventV1 userSignedUpEventV1 => Apply(userSignedUpEventV1),
            _ => throw new InvalidOperationException($"Unknown event for {nameof(UserState)}."),
        };
    }

    private UserState Apply(UserSignedUpEventV1 @event) => this with
    {
        Id = @event.Id,
        Name = @event.Name,
        Email = @event.Email
    };
}

