using System.ComponentModel.DataAnnotations;

namespace EventSourcingKit;

public sealed class ObservationRetryPolicy
{
    [Range(0, int.MaxValue)]
    public int MaxRetryAttempts { get; set; } = 3;

    [Range(1, int.MaxValue)]
    public int InitialDelayInMs { get; set; } = 1000;

    [Range(1, int.MaxValue)]
    public int BackOffFactor { get; set; } = 2;

    [Range(1, int.MaxValue)]
    public int MaxDelayInMs { get; set; } = 30000;
}
