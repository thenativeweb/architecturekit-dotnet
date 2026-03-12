using Pulse.Replaying;
using Pulse.Tests.TestDomain.Events;

namespace Pulse.Tests.TestDomain.State;

/// <summary>
///   This model could be used on the write-side to protect invariants.
/// </summary>
public record UniqueUserEmailState : Pulse.Replaying.State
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
