using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.Testing;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class WaitForWrittenTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [Fact]
    public void ReturnsAtOnceIfTheViewHasSeenTheEventsAlready()
    {
        Assert.True(ViewAt("5").WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromHours(1), TestContext.Current.CancellationToken).IsCompletedSuccessfully);
        Assert.True(ViewAt("6").WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromHours(1), TestContext.Current.CancellationToken).IsCompletedSuccessfully);
    }

    [Fact]
    public void ReturnsAlthoughTheTokenIsCanceledIfTheViewHasSeenTheEventsAlready()
    {
        Assert.True(ViewAt("5").WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromHours(1), Canceled()).IsCompletedSuccessfully);
    }

    // The IDs are compared as numbers, under which 10 comes after 9.
    [Fact]
    public async Task WaitsForTheHighestIdAmongTheEvents()
    {
        string? waitedFor = null;
        var view = new WaitingView((revision, _) =>
        {
            waitedFor = revision;

            return Task.CompletedTask;
        });

        await view.WaitForWrittenAsync([Written("9"), Written("10"), Written("2")], TimeSpan.FromHours(1), TestContext.Current.CancellationToken);

        Assert.Equal("10", waitedFor);
    }

    [Fact]
    public async Task ReturnsOnceTheViewHasCaughtUp()
    {
        var view = ViewAt("4");
        var catchingUp = Task.Run(
            async () =>
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken);
                view.Seen("5");
            },
            TestContext.Current.CancellationToken);

        await view.WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        await catchingUp;
    }

    [Fact]
    public async Task ReturnsWithoutWaitingIfNoEventsWereWritten()
    {
        var view = new WaitingView((_, _) => throw new InvalidOperationException("The view must not be asked."));

        await view.WaitForWrittenAsync([], TimeSpan.FromHours(1), TestContext.Current.CancellationToken);
        await view.WaitForWrittenAsync([], TimeSpan.FromHours(1), Canceled());
    }

    // The timer counts in whole milliseconds, so it may run out a fraction of one early.
    [Fact]
    public async Task FailsIfTheViewDoesNotCatchUpInTime()
    {
        var stopwatch = Stopwatch.StartNew();

        var exception = await Assert.ThrowsAsync<NotCaughtUpException>(() =>
            ViewAt("4").WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken));

        Assert.Equal("The events were written, but the view did not catch up within 00:00:00.0500000.", exception.Message);
        Assert.True(stopwatch.Elapsed >= TimeSpan.FromMilliseconds(45), $"It waited only {stopwatch.Elapsed}.");
    }

    // Trying the write again would store its events twice, the view may still catch up, and only
    // the cancellation of the caller may look like one.
    [Fact]
    public async Task BelongsToNoCategoryIfTheViewDoesNotCatchUpInTimeSinceTheWriteHasSucceeded()
    {
        var exception = await Assert.ThrowsAsync<NotCaughtUpException>(() =>
            ViewAt("4").WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken));

        Assert.IsNotAssignableFrom<TransientException>(exception);
        Assert.IsNotAssignableFrom<PermanentException>(exception);
        Assert.IsNotAssignableFrom<DomainException>(exception);
        Assert.IsNotAssignableFrom<OutcomeUnknownException>(exception);
        Assert.IsNotAssignableFrom<OperationCanceledException>(exception);
        Assert.IsNotAssignableFrom<TimeoutException>(exception);
        Assert.Null(exception.InnerException);
    }

    [Fact]
    public async Task NamesTheTimeoutAsATimeSpanPrintsIt()
    {
        var exception = await Assert.ThrowsAsync<NotCaughtUpException>(() =>
            ViewAt("4").WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromMicroseconds(1500), TestContext.Current.CancellationToken));

        Assert.Equal("The events were written, but the view did not catch up within 00:00:00.0015000.", exception.Message);
    }

    [Fact]
    public async Task FailsWithTheCancellationOfTheCallerIfItComesFirst()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));

        var exception = await Assert.ThrowsAsync<NotCaughtUpException>(() =>
            ViewAt("4").WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromSeconds(5), cancellation.Token));

        Assert.Equal("The events were written, but waiting for the view was canceled.", exception.Message);
        Assert.Equal(cancellation.Token, Assert.IsType<OperationCanceledException>(exception.InnerException).CancellationToken);
    }

    [Fact]
    public async Task FailsWithTheCancellationOfTheCallerThatIsCanceledAlready()
    {
        var canceled = Canceled();

        var exception = await Assert.ThrowsAsync<NotCaughtUpException>(() =>
            ViewAt("4").WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromHours(1), canceled));

        Assert.Equal("The events were written, but waiting for the view was canceled.", exception.Message);
        Assert.Equal(canceled, Assert.IsType<OperationCanceledException>(exception.InnerException).CancellationToken);
    }

    // A view in a database may report the cancellation in words of its own, but the cancellation is
    // the cause.
    [Fact]
    public async Task FailsWithTheCancellationOfTheCallerRatherThanWhatTheViewMadeOfIt()
    {
        var canceled = Canceled();
        var view = new WaitingView((_, token) => throw new InvalidOperationException("Polling the revision failed.", new OperationCanceledException(token)));

        var exception = await Assert.ThrowsAsync<NotCaughtUpException>(() => view.WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromHours(1), canceled));

        Assert.Equal("The events were written, but waiting for the view was canceled.", exception.Message);
        Assert.Equal(canceled, Assert.IsType<OperationCanceledException>(exception.InnerException).CancellationToken);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailsWithAnyOtherExceptionOfTheView(bool isAtOnce)
    {
        var broken = new InvalidOperationException("The index is gone.");
        var view = new WaitingView(async (_, token) =>
        {
            if (!isAtOnce)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            throw broken;
        });

        var exception = await Assert.ThrowsAsync<NotCaughtUpException>(() =>
            view.WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken));

        Assert.Equal("The events were written, but the view could not be asked: The index is gone.", exception.Message);
        Assert.Same(broken, exception.InnerException);
    }

    // A view in a database may fail to read its revision for now.
    [Fact]
    public async Task KeepsTheCategoryOfAnExceptionOfTheViewBehindIt()
    {
        var view = new WaitingView((_, _) => throw new TransientException("Polling the revision failed: connection refused."));

        var exception = await Assert.ThrowsAsync<NotCaughtUpException>(() =>
            view.WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromHours(1), TestContext.Current.CancellationToken));

        Assert.IsType<TransientException>(exception.InnerException);
        Assert.Equal("The events were written, but the view could not be asked: Polling the revision failed: connection refused.", exception.Message);
    }

    // A view in a database may time out on its own.
    [Fact]
    public async Task FailsWithAnExceptionOfTheViewThatLooksLikeATimeoutIfTheTimeHasNotRunOut()
    {
        var timedOut = new OperationCanceledException("Reading the revision timed out.");
        var view = new WaitingView((_, _) => throw timedOut);

        var exception = await Assert.ThrowsAsync<NotCaughtUpException>(() =>
            view.WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromHours(1), TestContext.Current.CancellationToken));

        Assert.Same(timedOut, exception.InnerException);
        Assert.Equal("The events were written, but the view could not be asked: Reading the revision timed out.", exception.Message);
    }

    [Fact]
    public async Task WaitsForWhatExecuteWroteInAViewWhoseProjectionIsTracked()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var subject = UniqueNames.Subject("wait-for-written");
        var store = new Store(database.Client, Source);
        var view = View();
        var run = store.StartProjection(Subjects.Exact(subject), Projection.Tracking(Projection.From((_, _) => Task.CompletedTask), view), cancellationToken: cancellation.Token);
        await run.CaughtUp.WaitAsync(Patience, TestContext.Current.CancellationToken);

        var written = await store.ExecuteAsync(CounterDecider(), new Increment(subject, 1), TestContext.Current.CancellationToken);

        await view.WaitForWrittenAsync(written, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.True(view.WaitForAsync(written[0].Id, Canceled()).IsCompletedSuccessfully);

        await cancellation.CancelAsync();
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    // A mistake fails at once, before the events are looked at.
    [Fact]
    public void RefusesNullForTheViewAndTheEvents()
    {
        Assert.Equal("view", Assert.Throws<ArgumentNullException>(() => WaitAtOnce(null!, [], TimeSpan.FromSeconds(1))).ParamName);
        Assert.Equal("written", Assert.Throws<ArgumentNullException>(() => WaitAtOnce(ViewAt("5"), null!, TimeSpan.FromSeconds(1))).ParamName);
    }

    // A view that has to catch up with a write that has just happened takes some time, so waiting
    // no time at all would fail almost always. A mistake fails at once, before the events are
    // looked at, which is why there are none. Minus one millisecond is the infinite timeout of .NET.
    [Theory]
    [InlineData(-1000)]
    [InlineData(-1)]
    [InlineData(0)]
    public void RefusesATimeoutThatIsNotPositive(int milliseconds)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => WaitAtOnce(ViewAt("5"), [], TimeSpan.FromMilliseconds(milliseconds)));

        Assert.Equal("timeout", exception.ParamName);
    }

    // .NET waits for at most 2^32-2 milliseconds.
    [Fact]
    public void RefusesATimeoutLongerThanDotNetWaits()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            WaitAtOnce(ViewAt("5"), [], TimeSpan.FromMilliseconds(uint.MaxValue - 1) + TimeSpan.FromMilliseconds(1)));

        Assert.Equal("timeout", exception.ParamName);
    }

    [Fact]
    public void AcceptsTheShortestAndTheLongestTimeout()
    {
        Assert.True(ViewAt("5").WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromTicks(1), TestContext.Current.CancellationToken).IsCompletedSuccessfully);
        Assert.True(ViewAt("5").WaitForWrittenAsync(WrittenUpTo("5"), TimeSpan.FromMilliseconds(uint.MaxValue - 1), TestContext.Current.CancellationToken).IsCompletedSuccessfully);
    }

    private static InMemoryView<string, string> View() => new(item => item);

    // Starts waiting, and drops the task, so that a test sees whether a mistake fails at once
    // rather than with the task.
    private static void WaitAtOnce(IRevisioned view, IEnumerable<Event> written, TimeSpan timeout) =>
        _ = view.WaitForWrittenAsync(written, timeout, TestContext.Current.CancellationToken);

    // A view that has seen the event with the given ID.
    private static InMemoryView<string, string> ViewAt(string revision)
    {
        var view = View();
        view.Seen(revision);

        return view;
    }

    private static Event Written(string eventId) => Stored.Event("/counter/a", eventId, new Incremented(1));

    // The events a write returned, the last of which has the given ID.
    private static IReadOnlyList<Event> WrittenUpTo(string eventId) => [Written("1"), Written(eventId)];

    private static CancellationToken Canceled() => new(canceled: true);

    private static Decider<Increment, int> CounterDecider() =>
        Decider.For(new State<int>(0).Evolve<Incremented>((total, incremented) => total + incremented.By), (Increment command, int _) => [new Incremented(command.By)]);

    // A view whose WaitForAsync is the given function. WaitForWrittenAsync never asks for the
    // revision itself.
    private sealed class WaitingView(Func<string?, CancellationToken, Task> waitFor) : IRevisioned
    {
        public Task<string?> GetRevisionAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task WaitForAsync(string? revision, CancellationToken cancellationToken = default) => waitFor(revision, cancellationToken);
    }

    public sealed record Increment(string Subject, int By) : ICommand
    {
        public IReadOnlyList<Precondition> Preconditions => [Precondition.OnStateRead()];
    }

    public sealed record Incremented(int By) : IEvent<Incremented>
    {
        public static string EventType => "io.architecturekit.test.wait-for-written.incremented";
    }
}
