using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Xunit;

namespace ArchitectureKit.Tests;

public class ExceptionHandlerTests
{
    private const string Category = "ArchitectureKit.AspNetCore.HttpApi";

    // The middleware of ASP.NET Core adds no-cache to the no-store of the kit once the answer starts,
    // after everything the handler does, so the answer is still kept by no cache.
    [Fact]
    public async Task AnswersAFailureTheCallerCanFixWithItsStatusAndItsOwnTextWithoutLoggingIt()
    {
        await using var application = await StartAsync(app => app.MapGet("/books/{id}", (RequestDelegate)(_ => throw new NotFoundException("The book 42 is unknown."))));

        using var response = await application.GetTestClient().GetAsync(new Uri("/books/42", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.ToString());
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("{\"message\":\"The book 42 is unknown.\"}\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(Logs(application));
    }

    // ASP.NET Core leaves the logging of an exception that an IExceptionHandler handled to it, so
    // the failure is logged once, by the kit, with the route that the request took, although the
    // middleware has cleared the endpoint by the time the handler runs.
    [Fact]
    public async Task AnswersAnUnexpectedFailureWithAFixedTextAndLogsItOnceWithTheRouteOfTheRequest()
    {
        var failure = new InvalidOperationException("The shelf is on fire.");
        await using var application = await StartAsync(app => app.MapDelete("/books/{id}", (RequestDelegate)(_ => throw failure)));

        using var response = await application.GetTestClient().DeleteAsync(new Uri("/books/42", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("{\"message\":\"An internal server error occurred.\"}\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var record = Assert.Single(application.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level >= LogLevel.Warning);
        Assert.Equal(Category, record.Category);
        Assert.Equal(100, record.Id.Id);
        Assert.Same(failure, record.Exception);
        Assert.Equal("DELETE", record.GetStructuredStateValue("Method"));
        Assert.Equal("/books/{id}", record.GetStructuredStateValue("Route"));
        Assert.Equal("500", record.GetStructuredStateValue("Status"));
    }

    // The handlers run in the order of their registration, until one of them handles the exception,
    // and the one of the kit handles every exception.
    [Fact]
    public async Task LeavesAnExceptionToAHandlerThatIsRegisteredBeforeIt()
    {
        await using var application = await StartAsync(
            app =>
            {
                app.MapGet("/teapot", (RequestDelegate)(_ => throw new TimeoutException("The water is still cold.")));
                app.MapGet("/books/{id}", (RequestDelegate)(_ => throw new NotFoundException("The book 42 is unknown.")));
            },
            services => services.AddExceptionHandler<TeapotHandler>());
        var client = application.GetTestClient();

        using var ofItsOwn = await client.GetAsync(new Uri("/teapot", UriKind.Relative), TestContext.Current.CancellationToken);
        using var ofTheKit = await client.GetAsync(new Uri("/books/42", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal((HttpStatusCode)418, ofItsOwn.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, ofTheKit.StatusCode);
    }

    // The middleware does not start without a handler or a path in its options, unless ProblemDetails
    // are registered, so the kit sets a handler of its own, but only if the application set neither.
    [Fact]
    public void KeepsTheOptionsOfTheMiddlewareThatTheApplicationSets()
    {
        static ExceptionHandlerOptions OptionsOf(Action<IServiceCollection> configure)
        {
            var services = new ServiceCollection();
            configure(services);
            services.AddHttpApiExceptionHandler();

            return services.BuildServiceProvider().GetRequiredService<IOptions<ExceptionHandlerOptions>>().Value;
        }

        RequestDelegate ownHandler = _ => Task.CompletedTask;

        var withoutOptions = OptionsOf(_ => { });
        var withAPath = OptionsOf(services => services.Configure<ExceptionHandlerOptions>(options => options.ExceptionHandlingPath = "/error"));
        var withAHandler = OptionsOf(services => services.Configure<ExceptionHandlerOptions>(options => options.ExceptionHandler = ownHandler));

        Assert.NotNull(withoutOptions.ExceptionHandler);
        Assert.Null(withAPath.ExceptionHandler);
        Assert.Equal("/error", withAPath.ExceptionHandlingPath);
        Assert.Same(ownHandler, withAHandler.ExceptionHandler);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddHttpApiExceptionHandler());
    }

    private static Task<WebApplication> StartAsync(Action<WebApplication> configure, Action<IServiceCollection>? configureServices = null) =>
        TestApplication.StartAsync(
            app =>
            {
                app.UseExceptionHandler();
                configure(app);
            },
            services =>
            {
                configureServices?.Invoke(services);
                services.AddHttpApiExceptionHandler();
            });

    private static FakeLogRecord[] Logs(WebApplication application) =>
        [.. application.Services.GetFakeLogCollector().GetSnapshot().Where(record => record.Category == Category)];

    // Answers a timeout with 418, and leaves every other exception to the handlers after it.
    private sealed class TeapotHandler : IExceptionHandler
    {
        public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
        {
            if (exception is not TimeoutException)
            {
                return false;
            }

            httpContext.Response.StatusCode = 418;
            await httpContext.Response.WriteAsync("I am a teapot.", cancellationToken);

            return true;
        }
    }
}
