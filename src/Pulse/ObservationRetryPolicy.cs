namespace Pulse;

public sealed class ObservationRetryPolicy
{
    public int MaxRetryAttempts { get; set; } = 3;
    public int InitialDelayInMs { get; set; } = 1000;
    public int BackOffFactor { get; set; } = 2;
    public int MaxDelayInMs { get; set; } = 30000;
}
