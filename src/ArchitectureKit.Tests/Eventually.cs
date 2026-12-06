using System;
using System.Threading.Tasks;
using Xunit;

namespace ArchitectureKit.Tests;

// Waits until a condition holds, for what a projection run does on a task of its own, and fails
// the test if it does not hold in time. Only conditions that stay true once they hold are waited
// for, so that a test does not depend on when it looks.
public static class Eventually
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(20);

    public static Task HoldsAsync(Func<bool> condition) => HoldsAsync(() => Task.FromResult(condition()));

    public static async Task HoldsAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTimeOffset.UtcNow + Patience;
        while (!await condition())
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, "The condition did not hold in time.");
            await Task.Delay(Interval, TestContext.Current.CancellationToken);
        }
    }
}
