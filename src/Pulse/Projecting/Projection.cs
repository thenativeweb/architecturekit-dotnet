namespace Pulse.Projecting;

/// <summary>
///   Marks read-side projections that are built by continuously observing the event stream.
/// </summary>
public abstract record Projection<TId> : Unique<TId>
{
    /// <summary>
    ///   Metadata of the last projected event.
    /// </summary>
    public EventMetadata EventMetadata { get; init; } = null!;
}
