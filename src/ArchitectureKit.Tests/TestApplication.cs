using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ArchitectureKit.Tests;

// An application for a test that sends whole requests through its middleware, on the TestServer of
// ASP.NET Core, or on Kestrel.
public static class TestApplication
{
    public static Task<WebApplication> StartAsync(Action<WebApplication> configure, Action<IServiceCollection>? configureServices = null) =>
        StartAsync(builder => builder.WebHost.UseTestServer(), configure, configureServices);

    // An application on Kestrel, for a test that needs what only a real server does, such as
    // enforcing the limit of the body that an endpoint sets. It listens on a free port of the
    // loopback interface, which its first address names.
    public static Task<WebApplication> StartOnKestrelAsync(Action<WebApplication> configure, Action<IServiceCollection>? configureServices = null) =>
        StartAsync(builder => builder.WebHost.UseUrls("http://127.0.0.1:0"), configure, configureServices);

    private static async Task<WebApplication> StartAsync(Action<WebApplicationBuilder> configureServer, Action<WebApplication> configure, Action<IServiceCollection>? configureServices)
    {
        var builder = WebApplication.CreateSlimBuilder();
        configureServer(builder);

        // The application logs to a collector rather than to the console, so that a failure that a
        // test provokes on purpose does not show up in the output of the test run as if it were one.
        builder.Logging.ClearProviders();
        builder.Services.AddFakeLogging();
        configureServices?.Invoke(builder.Services);

        var application = builder.Build();
        configure(application);
        await application.StartAsync(TestContext.Current.CancellationToken);

        return application;
    }
}
