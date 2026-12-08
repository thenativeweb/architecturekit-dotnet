using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ArchitectureKit.Tests;

// The runs are driven by hand here (see ProjectionRunTests), apart from the one of a subject tree,
// which a store starts, since only a store tells the subject of the tree from the subjects below it.
//
// The Go port also checks that waiting leaves no goroutines behind once it returns, both when its
// context has ended and when the runs have caught up already, since it starts one for each run to
// hear from it. Waiting here starts no threads or tasks of its own: it registers on the token,
// which it releases once it returns, and waits with Task.WhenAny, which removes what it registered
// on the other tasks once one of them has completed. Neither can be counted from outside, so there
// is no such test here.
public class WaitCaughtUpTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task ReturnsOnceEveryRunHasCaughtUp()
    {
        var catalog = Run("catalog");
        var readers = Run("readers");

        var waiting = ProjectionRun.WaitCaughtUpAsync([catalog, readers], TestContext.Current.CancellationToken);
        catalog.CaughtUpNow();
        await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);

        Assert.False(waiting.IsCompleted);

        readers.CaughtUpNow();
        await waiting;
    }

    // A run may catch up while the waiting looks at it, after it has read the status of the run,
    // but before it waits for the run. The moment is short, so the run catches up after a delay
    // that changes from one attempt to the next, in order to hit it, which happens within a few
    // attempts if the waiting misses such a run.
    [Fact]
    public async Task DoesNotMissARunThatCatchesUpWhileItLooksAtTheRun()
    {
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var run = Run("catalog");
            using var isWaiting = new ManualResetEventSlim();

            var waiting = Task.Run(
                () =>
                {
                    isWaiting.Set();

                    return ProjectionRun.WaitCaughtUpAsync([run], TestContext.Current.CancellationToken);
                },
                TestContext.Current.CancellationToken);

            isWaiting.Wait(TestContext.Current.CancellationToken);
            Thread.SpinWait(attempt % 400);
            run.CaughtUpNow();

            var finished = await Task.WhenAny(waiting, Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

            Assert.True(finished == waiting, $"The waiting missed the run that caught up while it looked at it, in attempt {attempt}.");
            await waiting;
        }
    }

    [Fact]
    public async Task ReturnsAtOnceWithoutAnyRunAlsoOnceTheTokenIsCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await ProjectionRun.WaitCaughtUpAsync([], cancellation.Token);
    }

    // A run that has caught up counts as caught up, whatever happened since.
    [Fact]
    public async Task ReturnsForRunsThatHaveCaughtUpAlthoughTheyHaveEndedSinceAndTheTokenIsCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var stopped = Run("catalog");
        var failed = Run("readers");
        stopped.CaughtUpNow();
        stopped.Stop(error: null, cancellation.Token);
        failed.CaughtUpNow();
        failed.Stop(new PermanentException("The view is broken."), CancellationToken.None);

        await ProjectionRun.WaitCaughtUpAsync([stopped, failed], cancellation.Token);
    }

    [Fact]
    public async Task WaitsForEveryRunAtOnceAndFailsAsSoonAsOneOfThemEndsBeforeItHasCaughtUp()
    {
        var catalog = Run("catalog");
        var readers = Run("readers");
        var failure = new PermanentException("The view is broken.");

        var waiting = ProjectionRun.WaitCaughtUpAsync([catalog, readers], TestContext.Current.CancellationToken);
        readers.Stop(failure, CancellationToken.None);

        var exception = await Assert.ThrowsAsync<ProjectionNotCaughtUpException>(() => waiting);
        Assert.Equal("readers", exception.Projection);
        Assert.Same(failure, exception.InnerException);
    }

    [Fact]
    public async Task NamesARunThatFailsByItsName()
    {
        var run = Run("catalog", "/books");
        run.Stop(new PermanentException("The view is broken."), CancellationToken.None);

        var exception = await Assert.ThrowsAsync<ProjectionNotCaughtUpException>(() => ProjectionRun.WaitCaughtUpAsync([run], TestContext.Current.CancellationToken));

        Assert.Equal("The projection 'catalog' failed before it caught up.", exception.Message);
        Assert.Equal("catalog", exception.Projection);
        Assert.Equal("/books", exception.Subject);
    }

    [Fact]
    public async Task NamesARunWithoutANameByItsSubject()
    {
        var run = Run(name: null, "/books");
        run.Stop(new PermanentException("The view is broken."), CancellationToken.None);

        var exception = await Assert.ThrowsAsync<ProjectionNotCaughtUpException>(() => ProjectionRun.WaitCaughtUpAsync([run], TestContext.Current.CancellationToken));

        Assert.Equal("The projection of the subject '/books' failed before it caught up.", exception.Message);
        Assert.Null(exception.Projection);
        Assert.Equal("/books", exception.Subject);
    }

    // The database holds one event below the subject of the tree, which the projection fails to
    // apply, and keeps the observation open, so that the run ends only on that failure.
    [Fact]
    public async Task NamesARunWithoutANameByItsSubjectAlsoWhenItReadsTheSubjectsBelowIt()
    {
        var events = FakeDatabase.HashedEvents("/books/42", ("io.architecturekit.test.wait-caught-up.book-acquired", """{"title":"2001"}"""));
        var fakeDatabase = new FakeDatabase(request => request.Path == FakeDatabase.ObserveEventsPath ? FakeDatabase.Held([]) : FakeDatabase.Events(events));
        var failure = new PermanentException("The view is broken.");

        var run = new Store(fakeDatabase.CreateClient(), "https://architecturekit.test")
            .StartProjection(Subjects.Tree("/books"), Projection.From((_, _) => throw failure), cancellationToken: TestContext.Current.CancellationToken);
        var exception = await Assert.ThrowsAsync<ProjectionNotCaughtUpException>(() =>
            ProjectionRun.WaitCaughtUpAsync([run], TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken));

        Assert.Equal("The projection of the subject '/books' failed before it caught up.", exception.Message);
        Assert.Null(exception.Projection);
        Assert.Equal("/books", exception.Subject);
        Assert.Same(failure, Assert.IsType<ProjectionFailedException>(exception.InnerException).InnerException);
    }

    // A run that was stopped before it caught up has not caught up all the same, which must not
    // look like success. It ended without a failure, so the exception has no inner one.
    [Fact]
    public async Task FailsForARunThatWasStoppedBeforeItCaughtUp()
    {
        var named = Run("catalog");
        var unnamed = Run(name: null, "/readers");
        named.Stop(error: null, CancellationToken.None);
        unnamed.Stop(error: null, CancellationToken.None);

        var namedException = await Assert.ThrowsAsync<ProjectionNotCaughtUpException>(() => ProjectionRun.WaitCaughtUpAsync([named], TestContext.Current.CancellationToken));
        var unnamedException = await Assert.ThrowsAsync<ProjectionNotCaughtUpException>(() => ProjectionRun.WaitCaughtUpAsync([unnamed], TestContext.Current.CancellationToken));

        Assert.Equal("The projection 'catalog' stopped before it caught up.", namedException.Message);
        Assert.Null(namedException.InnerException);
        Assert.Equal("The projection of the subject '/readers' stopped before it caught up.", unnamedException.Message);
    }

    // The order is that of the given runs, not that in which they ended, so that the answer does
    // not depend on timing.
    [Fact]
    public async Task FailsWithTheFirstOfTheGivenRunsThatFailed()
    {
        var catalog = Run("catalog");
        var readers = Run("readers");
        readers.Stop(new PermanentException("The readers are broken."), CancellationToken.None);
        catalog.Stop(new PermanentException("The catalog is broken."), CancellationToken.None);

        var exception = await Assert.ThrowsAsync<ProjectionNotCaughtUpException>(() => ProjectionRun.WaitCaughtUpAsync([catalog, readers], TestContext.Current.CancellationToken));

        Assert.Equal("catalog", exception.Projection);
    }

    [Fact]
    public async Task NamesTheFirstOfTheGivenRunsThatStopped()
    {
        var catalog = Run("catalog");
        var readers = Run("readers");
        readers.Stop(error: null, CancellationToken.None);
        catalog.Stop(error: null, CancellationToken.None);

        var exception = await Assert.ThrowsAsync<ProjectionNotCaughtUpException>(() => ProjectionRun.WaitCaughtUpAsync([catalog, readers], TestContext.Current.CancellationToken));

        Assert.Equal("catalog", exception.Projection);
    }

    // The failure of a run tells why, so it comes before the token that was canceled, and before a
    // run that stopped, which usually stopped because the same token was canceled.
    [Fact]
    public async Task PrefersTheFailureOfARunToTheTokenAndToARunThatStopped()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var stopped = Run("catalog");
        var failed = Run("readers");
        stopped.Stop(error: null, cancellation.Token);
        failed.Stop(new PermanentException("The view is broken."), CancellationToken.None);

        var exception = await Assert.ThrowsAsync<ProjectionNotCaughtUpException>(() => ProjectionRun.WaitCaughtUpAsync([stopped, failed], cancellation.Token));

        Assert.Equal("readers", exception.Projection);
    }

    [Fact]
    public async Task PrefersTheTokenToARunThatStopped()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var run = Run("catalog");
        run.Stop(error: null, cancellation.Token);

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProjectionRun.WaitCaughtUpAsync([run], cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    [Fact]
    public async Task FailsWhenItsTokenIsCanceledWhileItWaits()
    {
        using var cancellation = new CancellationTokenSource();
        var run = Run("catalog");

        var waiting = ProjectionRun.WaitCaughtUpAsync([run], cancellation.Token);
        await cancellation.CancelAsync();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    // The runs are checked as soon as the waiting is called, rather than once its task is awaited,
    // as every other asynchronous method of the kit does.
    [Fact]
    public void RefusesNullAtOnceBeforeItWaits()
    {
        var run = Run("catalog");

        Assert.Equal("runs", Assert.Throws<ArgumentNullException>(() => WaitAtOnce(null!)).ParamName);
        var exception = Assert.Throws<ArgumentException>(() => WaitAtOnce([run, null!]));

        Assert.Equal("runs", exception.ParamName);
        Assert.StartsWith("The runs hold a run that is null.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TakesTheRunsAsAnyEnumerable()
    {
        var run = Run("catalog");
        run.CaughtUpNow();

        await ProjectionRun.WaitCaughtUpAsync(Enumerate(run), TestContext.Current.CancellationToken);
    }

    private static ProjectionRun Run(string? name, string subject = "/books") => new(name, subject, TimeProvider.System);

    // Starts waiting, and drops the task, so that a test sees whether a mistake fails at once
    // rather than with the task.
    private static void WaitAtOnce(IEnumerable<ProjectionRun> runs) =>
        _ = ProjectionRun.WaitCaughtUpAsync(runs, TestContext.Current.CancellationToken);

    private static IEnumerable<ProjectionRun> Enumerate(params ProjectionRun[] runs)
    {
        foreach (var run in runs)
        {
            yield return run;
        }
    }
}
