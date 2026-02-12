namespace Pulse;

public abstract record Unique<TId>
{
    public TId Id { get; init; } = default!;
}
