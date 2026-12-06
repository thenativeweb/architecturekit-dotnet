using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ArchitectureKit.Tests;

// The run is driven by hand here, through the functions the store reports its progress with, so
// that every phase can be reached at will. The tests of StartProjection drive it for real.
public class ProjectionRunTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Start);

    [Fact]
    public void StartsToCatchUp()
    {
        var run = new ProjectionRun("catalog", "/books", _time);

        Assert.Equal("catalog", run.Name);
        Assert.Equal(Phase.CatchingUp, run.Status.Phase);
        Assert.Equal(Start, run.Status.Since);
        Assert.Null(run.Status.Error);
        Assert.Equal(0, run.Status.Attempts);
        Assert.Null(run.Status.Revision);
        Assert.False(run.Status.HasCaughtUp);
        Assert.False(run.CaughtUp.IsCompleted);
        Assert.False(run.Completion.IsCompleted);
    }

    [Fact]
    public void TellsWhenItHasCaughtUp()
    {
        var run = new ProjectionRun(null, "/books", _time);
        _time.Advance(TimeSpan.FromSeconds(3));

        run.CaughtUpNow();

        Assert.True(run.CaughtUp.IsCompletedSuccessfully);
        Assert.Equal(Phase.Live, run.Status.Phase);
        Assert.Equal(Start.AddSeconds(3), run.Status.Since);
        Assert.True(run.Status.HasCaughtUp);
    }

    [Fact]
    public void RecordsTheLastEventThatIsCommitted()
    {
        var run = new ProjectionRun(null, "/books", _time);

        run.Committed("41");
        run.Committed("42");

        Assert.Equal("42", run.Status.Revision);
    }

    // The beginning of a disruption tells how long the projection has not been up to date, rather
    // than when the latest attempt began.
    [Fact]
    public void ReportsADisruptionAndKeepsItsBeginning()
    {
        var run = new ProjectionRun(null, "/books", _time);
        run.CaughtUpNow();
        var first = new TransientException("The stream broke off.");
        var second = new TransientException("The database cannot be reached.");

        _time.Advance(TimeSpan.FromSeconds(1));
        run.Disrupted(first);
        _time.Advance(TimeSpan.FromSeconds(1));
        run.Disrupted(second);

        Assert.Equal(Phase.Reconnecting, run.Status.Phase);
        Assert.Equal(Start.AddSeconds(1), run.Status.Since);
        Assert.Same(second, run.Status.Error);
        Assert.Equal(2, run.Status.Attempts);
        Assert.True(run.Status.HasCaughtUp);
    }

    [Fact]
    public void IsLiveAgainAfterADisruption()
    {
        var run = new ProjectionRun(null, "/books", _time);
        run.CaughtUpNow();
        run.Disrupted(new TransientException("The stream broke off."));
        _time.Advance(TimeSpan.FromSeconds(5));

        run.CaughtUpNow();

        Assert.Equal(Phase.Live, run.Status.Phase);
        Assert.Equal(Start.AddSeconds(5), run.Status.Since);
        Assert.Null(run.Status.Error);
        Assert.Equal(0, run.Status.Attempts);
    }

    // Unlike the observer of reconnects, the status starts the attempts over whenever the run has
    // caught up, even if the stream ends again right away.
    [Fact]
    public void StartsTheAttemptsOverWheneverTheRunHasCaughtUp()
    {
        var run = new ProjectionRun(null, "/books", _time);

        run.Disrupted(new TransientException("The stream broke off."));
        run.Disrupted(new TransientException("The stream broke off."));
        run.CaughtUpNow();
        run.Disrupted(new TransientException("The stream broke off."));

        Assert.Equal(1, run.Status.Attempts);
    }

    // A projection is stopped by canceling its token, so that is no failure.
    [Fact]
    public async Task CompletesWhenItIsStoppedAfterItHasCaughtUp()
    {
        var run = new ProjectionRun(null, "/books", _time);
        run.CaughtUpNow();
        run.Disrupted(new TransientException("The stream broke off."));
        _time.Advance(TimeSpan.FromSeconds(2));

        run.Stop(error: null, CancellationToken.None);

        await run.Completion;
        await run.CaughtUp;
        Assert.Equal(Phase.Stopped, run.Status.Phase);
        Assert.Equal(Start.AddSeconds(2), run.Status.Since);
        Assert.Null(run.Status.Error);
        Assert.Equal(0, run.Status.Attempts);
        Assert.True(run.Status.HasCaughtUp);
    }

    [Fact]
    public async Task FailsWithTheFailureItEndsWith()
    {
        var run = new ProjectionRun(null, "/books", _time);
        run.CaughtUpNow();
        var failure = new PermanentException("The view is broken.");

        run.Stop(failure, CancellationToken.None);

        Assert.Same(failure, await Assert.ThrowsAsync<PermanentException>(() => run.Completion));
        Assert.Same(failure, run.Status.Error);
        Assert.True(run.CaughtUp.IsCompletedSuccessfully);
    }

    // A run that ends before it has caught up never will, so CaughtUp ends as well, rather than
    // waiting forever.
    [Fact]
    public async Task FailsToCatchUpWithTheFailureItEndsWithBeforeItHasCaughtUp()
    {
        var run = new ProjectionRun(null, "/books", _time);
        var failure = new PermanentException("The view is broken.");

        run.Stop(failure, CancellationToken.None);

        Assert.Same(failure, await Assert.ThrowsAsync<PermanentException>(() => run.CaughtUp));
        Assert.Same(failure, await Assert.ThrowsAsync<PermanentException>(() => run.Completion));
        Assert.False(run.Status.HasCaughtUp);
    }

    [Fact]
    public async Task CancelsCatchingUpWhenItIsStoppedBeforeItHasCaughtUp()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var run = new ProjectionRun(null, "/books", _time);

        run.Stop(error: null, cancellation.Token);

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.CaughtUp);
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        await run.Completion;
        Assert.Equal(Phase.Stopped, run.Status.Phase);
    }

    [Fact]
    public void HandsOutASnapshotOfTheStatus()
    {
        var run = new ProjectionRun(null, "/books", _time);
        var before = run.Status;

        run.CaughtUpNow();

        Assert.Equal(Phase.CatchingUp, before.Phase);
        Assert.Equal(Phase.Live, run.Status.Phase);
    }
}
