using System;

namespace ArchitectureKit;

internal static class Waiting
{
    // The longest time that .NET waits for, as Task.Delay and the timer of a cancellation token
    // source refuse a longer one.
    public static readonly TimeSpan Longest = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
}
