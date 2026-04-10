namespace Pulse.Projecting;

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
    ///   Metadata of the projected event that produced this projection state.
    ///   Create reducers must set this to the incoming event; update reducers
    ///   inherit it via <c>with</c> and the projector advances it on each reduce.
    /// </summary>
    public required EventMetadata EventMetadata { get; init; }
}
