namespace Pulse.Projecting;

public abstract record Projection<TId>
{
    public TId Id { get; init; } = default!;

    public EventMetadata EventMetadata { get; init; } = null!;
}
