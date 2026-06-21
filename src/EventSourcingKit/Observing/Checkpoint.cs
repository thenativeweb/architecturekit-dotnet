namespace EventSourcingKit.Observing;

/// <summary>
///     Contains the last successfully processed event id, null if no event was processed
/// </summary>
public record Checkpoint(
    uint? EventId = null
);
