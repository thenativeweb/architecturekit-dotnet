using System.Collections.Generic;
using EventSourcingKit.Replaying;
using EventSourcingKit.Tests.TestDomain.Events;

namespace EventSourcingKit.Tests.TestDomain.State;

/// <summary>
///   This model could be used on the write-side to protect invariants.
/// </summary>
public record UniqueUserEmailState : EventSourcingKit.Replaying.State
{
    public HashSet<string> Emails { get; init; } = [];
}

public class UserSignedUpEventV1Reducer : IUpsertReducer<UniqueUserEmailState, UserSignedUpEventV1>
{
    public UniqueUserEmailState Apply(
        UniqueUserEmailState? state,
        Event<UserSignedUpEventV1> @event
    )
    {
        var newState = state ?? new UniqueUserEmailState();

        return newState with { Emails = [.. newState.Emails, @event.Data.Email] };
    }
}
