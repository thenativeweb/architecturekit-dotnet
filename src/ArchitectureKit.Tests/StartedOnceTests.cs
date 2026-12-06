using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.Testing;
using Xunit;

namespace ArchitectureKit.Tests;

public class StartedOnceTests
{
    [Fact]
    public async Task StartsOnceForEveryCaller()
    {
        var starts = 0;
        var started = new StartedOnce<object>(async () =>
        {
            Interlocked.Increment(ref starts);
            await Task.Delay(50, TestContext.Current.CancellationToken);
            return new object();
        });

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(() => started.GetAsync(TestContext.Current.CancellationToken))));

        Assert.Equal(1, starts);
        Assert.All(results, result => Assert.Same(results[0], result));
    }

    // A failed start is not tried again: every caller fails with the same failure, rather than
    // waiting for another start that would most likely fail as well.
    [Fact]
    public async Task FailsEveryCallerWithTheSameFailureOnceStartingHasFailed()
    {
        var starts = 0;
        var started = new StartedOnce<object>(() =>
        {
            Interlocked.Increment(ref starts);
            throw new InvalidOperationException("Starting the shared database failed: Docker is not running.");
        });

        var first = await Assert.ThrowsAsync<InvalidOperationException>(() => started.GetAsync(TestContext.Current.CancellationToken));
        var second = await Assert.ThrowsAsync<InvalidOperationException>(() => started.GetAsync(TestContext.Current.CancellationToken));

        Assert.Same(first, second);
        Assert.Equal(1, starts);
    }

    // A test that stops waiting, for example since it timed out, does not stop the start, so that
    // the tests after it get what was started.
    [Fact]
    public async Task StartsOnceAndHandsTheOutcomeToACallerAfterOneThatStoppedWaiting()
    {
        var release = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new StartedOnce<object>(() => release.Task);
        using var stoppedWaiting = new CancellationTokenSource();

        var first = started.GetAsync(stoppedWaiting.Token);
        await stoppedWaiting.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        var value = new object();
        release.SetResult(value);

        Assert.Same(value, await started.GetAsync(TestContext.Current.CancellationToken));
    }
}
