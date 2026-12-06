using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ArchitectureKit.Tests;

public class InMemoryViewRevisionTests
{
    [Fact]
    public async Task HasSeenNothingWhenFresh()
    {
        Assert.Null(await RevisionOfAsync(View()));
    }

    // A view in memory has nothing to fail at.
    [Fact]
    public async Task IgnoresTheTokenWhenAskedForItsRevision()
    {
        var view = View();
        view.Seen("5");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        Assert.Equal("5", await view.GetRevisionAsync(cancellation.Token));
    }

    // An event that arrives twice, or out of order after a restart, must not pull the revision
    // back. Each is checked on its own, since the event that arrives twice would move a revision
    // that went back forward again.
    [Fact]
    public async Task MovesTheRevisionForwardOnly()
    {
        var view = View();

        view.Seen("5");
        Assert.Equal("5", await RevisionOfAsync(view));

        view.Seen("3");
        Assert.Equal("5", await RevisionOfAsync(view));
        view.Seen("5");
        Assert.Equal("5", await RevisionOfAsync(view));

        view.Seen("12");
        Assert.Equal("12", await RevisionOfAsync(view));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("9223372036854775808")]
    public async Task IgnoresWhatIsNotARevision(string eventId)
    {
        var view = View();
        view.Seen("5");

        view.Seen(eventId);

        Assert.Equal("5", await RevisionOfAsync(view));
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNullForTheEventId()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => View().Seen(null!));

        Assert.Equal("eventId", exception.ParamName);
    }

    // No revision, an older one, and the same one.
    [Theory]
    [InlineData(null)]
    [InlineData("9")]
    [InlineData("10")]
    public void ReturnsAtOnceForARevisionThatIsReachedAlready(string? revision)
    {
        var view = View();
        view.Seen("10");

        Assert.True(view.WaitForAsync(revision, TestContext.Current.CancellationToken).IsCompletedSuccessfully);
    }

    [Fact]
    public void ReturnsAtOnceForNoRevisionWhileTheViewHasSeenNothing()
    {
        Assert.True(View().WaitForAsync(null, TestContext.Current.CancellationToken).IsCompletedSuccessfully);
    }

    [Fact]
    public async Task ReturnsWhenTheRevisionArrives()
    {
        var view = View();
        var waiting = view.WaitForAsync("3", TestContext.Current.CancellationToken);

        // Everything below the wanted revision leaves the waiter waiting.
        view.Seen("1");
        view.Seen("2");
        await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        Assert.False(waiting.IsCompleted);

        view.Seen("3");

        await waiting.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task EndsWaitingWithTheToken()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => View().WaitForAsync("1", cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    [Fact]
    public async Task RefusesToWaitForWhatIsNotARevision()
    {
        await Assert.ThrowsAsync<NotARevisionException>(() => View().WaitForAsync("soon", TestContext.Current.CancellationToken));
    }

    // Several steps, so that the waiters go around their loop more than once.
    [Fact]
    public async Task WakesEveryWaiter()
    {
        var view = View();
        var waiters = Enumerable.Range(0, 10).Select(_ => view.WaitForAsync("4", TestContext.Current.CancellationToken)).ToList();

        foreach (var eventId in new[] { "1", "2", "3", "4" })
        {
            view.Seen(eventId);
        }

        await Task.WhenAll(waiters).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    // A query takes the interface rather than the view, so that a view in a database can stand in
    // for the one in memory later on.
    [Fact]
    public async Task RecordsAndHandsOutItsRevisionThroughTheInterfaces()
    {
        var view = View();
        IRevisionSink sink = view;
        IRevisioned revisioned = view;

        sink.Seen("7");

        Assert.Equal("7", await revisioned.GetRevisionAsync(TestContext.Current.CancellationToken));
        await revisioned.WaitForAsync("7", TestContext.Current.CancellationToken);
    }

    private static InMemoryView<string, string> View() => new(item => item);

    private static Task<string?> RevisionOfAsync(InMemoryView<string, string> view) => view.GetRevisionAsync(TestContext.Current.CancellationToken);
}
