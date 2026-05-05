namespace Pulse.Examples.Cli.Events;

[EventType("de.pulse.tests.user-signed-up.v1")]
public record UserSignedUpEventV1(
    Guid UserId,
    string FullName,
    string Email
) : IEventData;
