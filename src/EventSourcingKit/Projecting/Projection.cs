namespace EventSourcingKit.Projecting;

/// <summary>
///   Marks read-side projections that are built by continuously observing the event stream.
/// </summary>
public abstract record Projection<TId> : Projection, IUnique<TId>
{
    public TId Id { get; init; } = default!;
}

/// <summary>
///   Marks read-side projections that are built by continuously observing the event stream.
/// </summary>
public abstract record Projection
{
    /// <summary>
    ///   Metadata of the last projected event.
    /// </summary>
    public EventMetadata EventMetadata { get; init; } = null!;
}
