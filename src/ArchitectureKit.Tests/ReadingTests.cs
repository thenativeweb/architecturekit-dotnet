using System;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace ArchitectureKit.Tests;

public class ReadingTests
{
    private static readonly IRevisioned View = new StillView();

    [Fact]
    public void NamesTheHeadersAndTheWaitOfTheKit()
    {
        Assert.Equal("Wait-For-Revision", HttpApi.WaitForRevisionHeader);
        Assert.Equal("Revision", HttpApi.RevisionHeader);
        Assert.Equal(TimeSpan.FromSeconds(5), HttpApi.DefaultWait);
    }

    [Fact]
    public void ReadsARevisionedViewWithTheDefaultWait()
    {
        var reading = Reading.Revisioned(View);

        Assert.Same(View, reading.View);
        Assert.Equal(HttpApi.DefaultWait, reading.Wait);
        Assert.True(reading.IsRevisioned);
        Assert.Null(reading.Varies);
    }

    [Fact]
    public void AwaitsAViewWithTheDefaultWait()
    {
        var reading = Reading.Awaiting(View);

        Assert.Same(View, reading.View);
        Assert.Equal(HttpApi.DefaultWait, reading.Wait);
        Assert.False(reading.IsRevisioned);
        Assert.Null(reading.Varies);
    }

    // No wait at all answers with the view as it is, which a caller may want for a view that is
    // mostly up to date.
    [Theory]
    [InlineData(0)]
    [InlineData(250)]
    public void TakesAWaitOfItsOwn(int milliseconds)
    {
        var wait = TimeSpan.FromMilliseconds(milliseconds);

        Assert.Equal(wait, Reading.Revisioned(View, wait).Wait);
        Assert.Equal(wait, Reading.Awaiting(View, wait).Wait);
    }

    [Fact]
    public void VariesARevisionedReading()
    {
        Func<HttpContext, string> varies = httpContext => httpContext.Request.Headers.AcceptLanguage.ToString();

        var reading = Reading.Revisioned(View, TimeSpan.FromSeconds(1)).Varying(varies);

        Assert.Same(View, reading.View);
        Assert.Equal(TimeSpan.FromSeconds(1), reading.Wait);
        Assert.True(reading.IsRevisioned);
        Assert.Same(varies, reading.Varies);
    }

    // .NET waits for at most 2^32-2 milliseconds, so a longer wait could not be kept.
    [Fact]
    public void RefusesAWaitThatCannotBeKept()
    {
        var negative = TimeSpan.FromMilliseconds(-1);
        var tooLong = TimeSpan.FromMilliseconds(uint.MaxValue);

        Assert.Throws<ArgumentOutOfRangeException>(() => Reading.Revisioned(View, negative));
        Assert.Throws<ArgumentOutOfRangeException>(() => Reading.Awaiting(View, negative));
        Assert.Throws<ArgumentOutOfRangeException>(() => Reading.Revisioned(View, tooLong));
        Assert.Throws<ArgumentOutOfRangeException>(() => Reading.Awaiting(View, tooLong));
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => Reading.Revisioned(null!));
        Assert.Throws<ArgumentNullException>(() => Reading.Awaiting(null!));
        Assert.Throws<ArgumentNullException>(() => Reading.Revisioned(View).Varying(null!));
    }

    // A view that never moves on, which these tests do not wait for.
    private sealed class StillView : IRevisioned
    {
        public Task<string?> GetRevisionAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task WaitForAsync(string? revision, CancellationToken cancellationToken = default) => Task.Delay(Timeout.Infinite, cancellationToken);
    }
}
