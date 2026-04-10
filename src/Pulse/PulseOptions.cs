using System.ComponentModel.DataAnnotations;

namespace Pulse;

public sealed class PulseOptions
{
    /// <summary>
    ///   The source property to be used when publishing events
    /// </summary>
    [Required]
    public required string Source { get; set; }

    /// <summary>
    ///   A common prefix prepended to all subjects
    /// </summary>
    public required Subject? SubjectPrefix { get; set; }

    /// <summary>
    ///   Path to the public key file to be used for event signature verification
    /// </summary>
    public required string? PublicKeyFilePath { get; set; }

    /// <summary>
    ///   How to verify event integrity
    /// </summary>
    public required EventVerificationPolicy EventVerificationPolicy { get; set; }

    /// <summary>
    ///   Whether to throw an exception at startup if there are events in the event store which are not discovered in code
    /// </summary>
    public required bool RequireEvents { get; set; }

    /// <summary>
    ///   Whether to throw an exception at startup if event types do not have schemas
    /// </summary>
    public required bool RequireSchemasForAllEvents { get; set; }

    /// <summary>
    ///   If true, schemas will be automatically registered for any events that are missing schemas in the event store
    /// </summary>
    public required bool AutoRegisterEventSchemas { get; set; }

    /// <summary>
    ///   Resilience policy
    /// </summary>
    public required ObservationRetryPolicy ObservationRetryPolicy { get; set; } = new();
}
