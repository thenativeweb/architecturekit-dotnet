using Pulse.Annotations;

namespace Pulse.Examples.RestMediatrEntityFramework.Application.Users.Events;

[EventType("de.pulse.tests.user-signed-up.v1")]
public record UserSignedUpEventV1(
    Guid Id,
    string Name,
    string Email
) : IEventData;

