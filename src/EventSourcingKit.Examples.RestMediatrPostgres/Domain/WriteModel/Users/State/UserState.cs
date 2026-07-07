using System;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.WriteModel.Users.Events;
using EventSourcingKit.Replaying;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Domain.WriteModel.Users.State;

/// <summary>
///   This model could be used on the writing (or command) side to protect invariants.
/// </summary>
public record UserState : State<Guid>
{
    public string Name { get; init; } = null!;
    public string Email { get; init; } = null!;
}

public class UserSignedUpEventV1Reducer : ICreateReducer<UserState, Guid, UserSignedUpEventV1>
{
    public UserState Create(Event<UserSignedUpEventV1> @event)
        => new()
        {
            Id = @event.Data.Id,
            Name = @event.Data.Name,
            Email = @event.Data.Email
        };
}
