using Pulse.Annotations;
using Pulse.Examples.RestMediatrEntityFramework.Application.Users.Events;

namespace Pulse.Examples.RestMediatrEntityFramework.Application.Users.Models;

/// <summary>
///   This model could be used on the writing (or command) side to protect invariants.
/// </summary>
public record User : IReplayable<User>
{
    public Guid Id { get; private init; }
    public string Name { get; private init; } = null!;
    public string Email { get; private init; } = null!;

    public User Apply(IEventData @event)
    {
        return @event switch
        {
            UserSignedUpEventV1 userSignedUpEventV1 => Apply(userSignedUpEventV1),
            _ => throw new InvalidOperationException($"Unknown event for {nameof(User)}."),
        };
    }

    private User Apply(UserSignedUpEventV1 @event) => this with
    {
        Id = @event.Id,
        Name = @event.Name,
        Email = @event.Email
    };
}

