using System;
using ArchitectureKit.DependencyInjection;
using EventSourcingDb;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ArchitectureKit.Tests;

// Under Native AOT, the kit would write the data of every event as {}, and derive empty schemas,
// which it would register for good, so it refuses to run there, rather than lose data silently.
// The tests never run under Native AOT, so they tell the kit that dynamic code is not supported.
public class NativeAotTests
{
    private const string Message = "ArchitectureKit does not support Native AOT, since it reads and writes the data of events by reflection; publish the application without PublishAot instead.";

    [Fact]
    public void RefusesToCreateAStoreUnderNativeAot()
    {
        var exception = Assert.Throws<NotSupportedException>(() =>
            new Store(() => throw new InvalidOperationException("The store must not get a client."), "https://architecturekit.test", options: null, logger: null, isDynamicCodeSupported: false));

        Assert.Equal(Message, exception.Message);
    }

    // The application fails while it registers its services, rather than once the store is first
    // resolved, which an application that only handles commands does with its first request.
    [Fact]
    public void RefusesToRegisterTheKitUnderNativeAot()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        var exception = Assert.Throws<NotSupportedException>(() => services.AddArchitectureKit(configuration, configureOptions: null, isDynamicCodeSupported: false));

        Assert.Equal(Message, exception.Message);
        Assert.Empty(services);
    }

    [Fact]
    public void CreatesAStoreWhereDynamicCodeIsSupported()
    {
        var store = new Store(() => throw new InvalidOperationException("The store must not get a client."), "https://architecturekit.test", options: null, logger: null, isDynamicCodeSupported: true);

        Assert.NotNull(store);
    }
}
