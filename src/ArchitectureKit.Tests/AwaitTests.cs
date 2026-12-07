using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ArchitectureKit.Tests;

public class AwaitTests
{
    private readonly FakeTimeProvider _time = new();

    [Fact]
    public async Task ReturnsAtOnceWithoutARevisionToWaitFor()
    {
        var view = new ControlledView();

        await HttpApi.AwaitAsync(Asking().HttpContext, view);

        Assert.Empty(view.Asked);
    }

    [Fact]
    public async Task ReturnsAtOnceForAnEmptyRevision()
    {
        var view = new ControlledView();

        await HttpApi.AwaitAsync(Asking("").HttpContext, view);

        Assert.Empty(view.Asked);
    }

    [Fact]
    public async Task WaitsForTheRevisionThatTheCallerNames()
    {
        var view = new ControlledView();

        var waiting = HttpApi.AwaitAsync(Asking("42").HttpContext, view);

        Assert.Equal(["42"], view.Asked);
        Assert.False(waiting.IsCompleted);

        view.Reach();
        await waiting;
    }

    // A revision that is not one is a mistake of the request, which would otherwise wait for the
    // full time, and then answer as if nothing were wrong.
    [Theory]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("18446744073709551616")]
    public async Task RefusesAValueThatIsNotARevision(string revision)
    {
        var view = new ControlledView();

        var exception = await Assert.ThrowsAsync<MalformedRequestException>(() => HttpApi.AwaitAsync(Asking(revision).HttpContext, view));

        var notARevision = Assert.IsType<NotARevisionException>(exception.InnerException);
        Assert.Equal(notARevision.Message, exception.Message);
        Assert.Equal(400, HttpApi.StatusFor(exception));
        Assert.Empty(view.Asked);
    }

    // Running out of time is no failure, since the caller is answered with the view as it is.
    [Fact]
    public async Task ReturnsOnceTheWaitHasRunOut()
    {
        var view = new ControlledView();

        var waiting = HttpApi.AwaitAsync(Asking("42").HttpContext, view, TimeSpan.FromSeconds(2));
        _time.Advance(TimeSpan.FromMilliseconds(1999));
        Assert.False(waiting.IsCompleted);

        _time.Advance(TimeSpan.FromMilliseconds(1));
        await waiting;
    }

    [Fact]
    public async Task WaitsForTheDefaultWaitWithoutAWaitOfItsOwn()
    {
        var view = new ControlledView();

        var waiting = HttpApi.AwaitAsync(Asking("42").HttpContext, view);
        _time.Advance(HttpApi.DefaultWait - TimeSpan.FromMilliseconds(1));
        Assert.False(waiting.IsCompleted);

        _time.Advance(TimeSpan.FromMilliseconds(1));
        await waiting;
    }

    [Fact]
    public async Task ReturnsAtOnceWithoutAWaitAtAll()
    {
        var view = new ControlledView();

        await HttpApi.AwaitAsync(Asking("42").HttpContext, view, TimeSpan.Zero);
    }

    // A view in a database may say in words of its own that it stopped waiting, which, once the wait
    // has run out, is no failure either.
    [Fact]
    public async Task ReturnsOnceTheWaitHasRunOutWhateverTheViewThrows()
    {
        var view = new ControlledView(onCanceled: () => new InvalidOperationException("The statement was canceled."));

        var waiting = HttpApi.AwaitAsync(Asking("42").HttpContext, view, TimeSpan.FromSeconds(2));
        _time.Advance(TimeSpan.FromSeconds(2));

        await waiting;
    }

    // Once the request has ended, nobody waits for the answer anymore, which is answered with 499,
    // and not logged.
    [Fact]
    public async Task FailsOnceTheRequestHasEnded()
    {
        var view = new ControlledView(onCanceled: () => new InvalidOperationException("The statement was canceled."));
        var exchange = Asking("42");
        using var aborting = new CancellationTokenSource();
        exchange.HttpContext.RequestAborted = aborting.Token;

        var waiting = HttpApi.AwaitAsync(exchange.HttpContext, view);
        await aborting.CancelAsync();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Equal(aborting.Token, exception.CancellationToken);
        Assert.Equal(499, HttpApi.StatusFor(exception));
    }

    [Fact]
    public async Task FailsAsTheViewFails()
    {
        var failure = new TransientException("The database is down.");
        var view = new ControlledView();

        var waiting = HttpApi.AwaitAsync(Asking("42").HttpContext, view);
        view.Fail(failure);

        Assert.Same(failure, await Assert.ThrowsAsync<TransientException>(() => waiting));
    }

    // .NET waits for at most 2^32-2 milliseconds, so a longer wait could not be kept.
    [Fact]
    public async Task RefusesAWaitThatCannotBeKept()
    {
        var httpContext = Asking("42").HttpContext;

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => HttpApi.AwaitAsync(httpContext, new ControlledView(), TimeSpan.FromMilliseconds(-1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => HttpApi.AwaitAsync(httpContext, new ControlledView(), TimeSpan.FromMilliseconds(uint.MaxValue)));
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesNull()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.AwaitAsync(null!, new ControlledView()));
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.AwaitAsync(Asking("42").HttpContext, null!));
    }

    private Exchange Asking(string? revision = null)
    {
        var exchange = new Exchange("QUERY", "/books", services => services.AddSingleton<TimeProvider>(_time));

        return revision is null ? exchange : exchange.WithHeader("Wait-For-Revision", revision);
    }

    // A view that reaches a revision, or fails, when a test says so, and that stops waiting when
    // the token says so, by default as .NET does, with an OperationCanceledException.
    private sealed class ControlledView(Func<Exception>? onCanceled = null) : IRevisioned
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<string?> Asked { get; } = [];

        public void Reach() => _reached.SetResult();

        public void Fail(Exception exception) => _reached.SetException(exception);

        public Task<string?> GetRevisionAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public async Task WaitForAsync(string? revision, CancellationToken cancellationToken = default)
        {
            Asked.Add(revision);

            try
            {
                await _reached.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (onCanceled is not null)
            {
                throw onCanceled();
            }
        }
    }
}
