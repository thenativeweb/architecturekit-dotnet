using System;
using Xunit;

namespace ArchitectureKit.Tests;

public class ReconnectOptionsTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    [Fact]
    public void WaitsASecondAtFirstAndAMinuteAtMostByDefault()
    {
        var options = new StoreOptions();

        Assert.Equal(TimeSpan.FromSeconds(1), options.InitialReconnectDelay);
        Assert.Equal(TimeSpan.FromMinutes(1), options.MaxReconnectDelay);
        Assert.Null(options.ReconnectObserver);
    }

    public static TheoryData<TimeSpan> DelaysThatAreNotPositive => new() { TimeSpan.Zero, TimeSpan.FromSeconds(-1) };

    [Theory]
    [MemberData(nameof(DelaysThatAreNotPositive))]
    public void RefusesAnInitialDelayThatIsNotPositive(TimeSpan initialDelay)
    {
        var exception = Assert.Throws<ArgumentException>(() => new Store(database.Client, Source, new StoreOptions { InitialReconnectDelay = initialDelay }));

        Assert.Equal("options", exception.ParamName);
        Assert.StartsWith($"The option InitialReconnectDelay needs a delay that is positive, not {initialDelay}.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RefusesAMaximumDelayBelowTheInitialDelay()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new Store(database.Client, Source, new StoreOptions { InitialReconnectDelay = TimeSpan.FromSeconds(2), MaxReconnectDelay = TimeSpan.FromSeconds(1) }));

        Assert.StartsWith(
            "The option MaxReconnectDelay needs a delay that is not below the one of the option InitialReconnectDelay, 00:00:02, not 00:00:01.",
            exception.Message,
            StringComparison.Ordinal);
    }

    // A maximum delay that is below an initial delay that is not positive either has only the
    // initial delay wrong, whose fix may fix the maximum as well.
    [Fact]
    public void NamesTheInitialDelayIfTheMaximumDelayIsBelowItAsWell()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new Store(database.Client, Source, new StoreOptions { InitialReconnectDelay = TimeSpan.Zero, MaxReconnectDelay = TimeSpan.FromSeconds(-1) }));

        Assert.StartsWith("The option InitialReconnectDelay needs a delay that is positive, not 00:00:00.", exception.Message, StringComparison.Ordinal);
    }

    // .NET waits for at most 4294967294 milliseconds, so a longer delay would end a run once its
    // delay has grown to it, rather than when the store is created.
    [Fact]
    public void RefusesAMaximumDelayAboveTheLongestThatDotNetCanWaitFor()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new Store(database.Client, Source, new StoreOptions { MaxReconnectDelay = TimeSpan.FromDays(60) }));

        Assert.Equal("options", exception.ParamName);
        Assert.StartsWith("The option MaxReconnectDelay needs a delay of at most 49.17:02:47.2940000, not 60.00:00:00.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AcceptsTheLongestMaximumDelayThatDotNetCanWaitFor()
    {
        _ = new Store(database.Client, Source, new StoreOptions { MaxReconnectDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1) });
    }

    // Equal delays make a projection wait as long on every attempt.
    [Fact]
    public void AcceptsDelaysThatAreEqual()
    {
        _ = new Store(database.Client, Source, new StoreOptions { InitialReconnectDelay = TimeSpan.FromSeconds(5), MaxReconnectDelay = TimeSpan.FromSeconds(5) });
    }
}
