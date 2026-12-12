using System;
using ArchitectureKit.DependencyInjection;
using EventSourcingDb;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ArchitectureKit.Tests;

// Under Native AOT, the kit would write the data of every event as {}, and derive empty schemas,
// and in a trimmed application, which turns off reflection for System.Text.Json, it would write
// only what the trimmer left of the data of events, so it refuses to run there, rather than lose
// data silently. The tests run neither under Native AOT nor trimmed, so they tell the kit that
// dynamic code is not supported, or that reflection is turned off.
public class UnsupportedRuntimeTests
{
    private const string NativeAotMessage = "ArchitectureKit does not support Native AOT, since it reads and writes the data of events by reflection; publish the application without PublishAot instead.";

    private const string TrimmingMessage = "ArchitectureKit does not support trimming, since it reads and writes the data of events by reflection, which is turned off for System.Text.Json here; publish the application without PublishTrimmed, and leave JsonSerializerIsReflectionEnabledByDefault on.";

    [Fact]
    public void RefusesToCreateAStoreUnderNativeAot()
    {
        var exception = Assert.Throws<NotSupportedException>(() => CreateStore(isDynamicCodeSupported: false, isReflectionEnabledByDefault: true));

        Assert.Equal(NativeAotMessage, exception.Message);
    }

    // The application fails while it registers its services, rather than once the store is first
    // resolved, which an application that only handles commands does with its first request.
    [Fact]
    public void RefusesToRegisterTheKitUnderNativeAot()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        var exception = Assert.Throws<NotSupportedException>(() => services.AddArchitectureKit(configuration, configureOptions: null, isDynamicCodeSupported: false, isReflectionEnabledByDefault: true));

        Assert.Equal(NativeAotMessage, exception.Message);
        Assert.Empty(services);
    }

    [Fact]
    public void RefusesToCreateAStoreWhereReflectionIsTurnedOff()
    {
        var exception = Assert.Throws<NotSupportedException>(() => CreateStore(isDynamicCodeSupported: true, isReflectionEnabledByDefault: false));

        Assert.Equal(TrimmingMessage, exception.Message);
    }

    [Fact]
    public void RefusesToRegisterTheKitWhereReflectionIsTurnedOff()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        var exception = Assert.Throws<NotSupportedException>(() => services.AddArchitectureKit(configuration, configureOptions: null, isDynamicCodeSupported: true, isReflectionEnabledByDefault: false));

        Assert.Equal(TrimmingMessage, exception.Message);
        Assert.Empty(services);
    }

    // Native AOT turns off reflection for System.Text.Json as well, so an application there is
    // told about Native AOT, which is what it has to change.
    [Fact]
    public void NamesNativeAotWhereReflectionIsTurnedOffAsWell()
    {
        var exception = Assert.Throws<NotSupportedException>(() => CreateStore(isDynamicCodeSupported: false, isReflectionEnabledByDefault: false));

        Assert.Equal(NativeAotMessage, exception.Message);
    }

    [Fact]
    public void CreatesAStoreWhereDynamicCodeIsSupportedAndReflectionIsOn()
    {
        var store = CreateStore(isDynamicCodeSupported: true, isReflectionEnabledByDefault: true);

        Assert.NotNull(store);
    }

    private static Store CreateStore(bool isDynamicCodeSupported, bool isReflectionEnabledByDefault) =>
        new(() => throw new InvalidOperationException("The store must not get a client."), "https://architecturekit.test", options: null, logger: null, isDynamicCodeSupported, isReflectionEnabledByDefault);
}
