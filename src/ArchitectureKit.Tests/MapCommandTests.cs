using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using EventSourcingDb.Types;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Xunit;

namespace ArchitectureKit.Tests;

public class MapCommandTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private static readonly State<Book> BookState =
        new State<Book>(new Book(null))
            .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader });

    private static readonly Decider<BorrowBook, Book> BorrowBookDecider =
        Decider.For(BookState, (BorrowBook command, Book book) =>
            book.Reader is null
                ? [new BookBorrowed(command.Reader)]
                : throw new DomainException($"The book is already borrowed by {book.Reader}."));

    private readonly string _books = UniqueNames.Subject("map-command");

    public sealed record Book(string? Reader);

    public sealed record BorrowRequest(string Reader);

    // The preconditions have no field of their own, so that two commands with the same subject and
    // reader are equal.
    public sealed record BorrowBook(string Subject, string Reader) : ICommand
    {
        public IReadOnlyList<Precondition> Preconditions => [Precondition.OnStateRead()];
    }

    public sealed record BookBorrowed(string Reader) : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.http.book-borrowed";
    }

    [Fact]
    public async Task AnswersACommandWithTheRevisionOfItsWrite()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand("POST", "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader), BorrowBookDecider));

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        var written = await ReadAsync($"{_books}/42");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal($"{{\"revision\":\"{Assert.Single(written).Id}\"}}\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TurnsTheRequestIntoACommandAsynchronously()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand(
                "POST",
                "/books/{id}/borrow",
                async (HttpContext httpContext, BorrowRequest request, NoUser _, CancellationToken cancellationToken) =>
                {
                    await Task.Delay(1, cancellationToken);

                    return new BorrowBook(BookOf(httpContext), request.Reader);
                },
                BorrowBookDecider));

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("jane", Assert.Single(await ReadAsync($"{_books}/42")).Data.GetProperty("reader").GetString());
    }

    [Fact]
    public async Task AnswersAFailureOfTheCommandWithItsStatus()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand("POST", "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader), BorrowBookDecider));

        using var first = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");
        using var second = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"john"}""");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
        Assert.Equal("""{"message":"The book is already borrowed by jane."}""" + "\n", await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    // An exception that the status table does not know is a mistake of the application, rather
    // than of the request, even if it comes from turning the request into a command.
    [Fact]
    public async Task AnswersAnUnknownFailureOfTurningTheRequestIntoACommandWith500()
    {
        Func<HttpContext, BorrowRequest, NoUser, BorrowBook> toCommand = (_, _, _) => throw new InvalidOperationException("The catalog is not loaded.");
        await using var application = await StartAsync(endpoints => endpoints.MapCommand("POST", "/books/{id}/borrow", toCommand, BorrowBookDecider));

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("""{"message":"An internal server error occurred."}""" + "\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var entry = Assert.Single(Logs(application), log => log.Id.Id == 100);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal("The request POST '/books/{id}/borrow' failed and was answered with the status 500.", entry.Message);
        Assert.Equal("The catalog is not loaded.", entry.Exception?.Message);
    }

    // An application whose commands all run elsewhere, or a test of its queries, needs no store, so
    // a missing one fails the command, and not the start of the application.
    [Fact]
    public async Task AnswersACommandWithoutAStoreWith500()
    {
        await using var application = await TestApplication.StartAsync(
            application => application.MapCommand("POST", "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader), BorrowBookDecider),
            services => services.AddPublicHttpApi());

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("""{"message":"An internal server error occurred."}""" + "\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(
            "The HTTP API has no store to execute the command with; register one with AddArchitectureKit.",
            Assert.Single(Logs(application), log => log.Id.Id == 100).Exception?.Message);
    }

    // The endpoint is one of ASP.NET Core, so that it can be named, authorized, or described
    // further, as any other endpoint.
    [Fact]
    public async Task LetsTheEndpointBeConfiguredFurther()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand("POST", "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader), BorrowBookDecider)
                .WithName("BorrowBook"));

        var endpoint = Assert.Single(application.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>());
        Assert.Equal("BorrowBook", endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName);
        Assert.Equal(["POST"], endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    [InlineData("ARCHIVE")]
    public async Task ExecutesACommandWithAMethodThatMayChangeSomething(string method)
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand(method, "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader), BorrowBookDecider));

        using var response = await SendAsync(application, method, "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(await ReadAsync($"{_books}/42"));
    }

    // A method that must not change anything, which ASP.NET Core matches whatever its case, would
    // let a command run for a request that a cache, a crawler, or a prefetching browser sends on its
    // own.
    [Theory]
    [InlineData("GET", "GET")]
    [InlineData("HEAD", "HEAD")]
    [InlineData("OPTIONS", "OPTIONS")]
    [InlineData("QUERY", "QUERY")]
    [InlineData("get", "GET")]
    public async Task RefusesAMethodThatMustNotChangeAnything(string method, string canonicalMethod)
    {
        await using var application = await StartAsync(_ => { });

        var exception = Assert.Throws<ArgumentException>(() =>
            application.MapCommand(method, "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader), BorrowBookDecider));

        Assert.Equal("method", exception.ParamName);
        Assert.Equal($"The method of a command has to be one that may change something, such as POST, not '{method}', since {canonicalMethod} must not change anything. (Parameter 'method')", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task RefusesAnEmptyMethod(string method)
    {
        await using var application = await StartAsync(_ => { });

        var exception = Assert.Throws<ArgumentException>(() =>
            application.MapCommand(method, "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader), BorrowBookDecider));

        Assert.Equal("method", exception.ParamName);
        Assert.Equal("The method of a command has to be given, such as POST. (Parameter 'method')", exception.Message);
    }

    // A command whose user cannot be determined would fail on every request, so it fails when it is
    // mapped, with the text that determining the user fails with.
    [Fact]
    public async Task RefusesAUserThatNoFunctionDetermines()
    {
        await using var application = await StartAsync(_ => { });

        var exception = Assert.Throws<InvalidOperationException>(() =>
            application.MapCommand("POST", "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, string user) => new BorrowBook(BookOf(httpContext), user), BorrowBookDecider));

        Assert.Equal(
            "The HTTP API has no function that determines a user of type 'System.String'; register one with AddHttpApi, or with AddPublicHttpApi for an application without users.",
            exception.Message);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesNull()
    {
        await using var application = await StartAsync(_ => { });
        Func<HttpContext, BorrowRequest, NoUser, BorrowBook> toCommand = (httpContext, request, _) => new BorrowBook(BookOf(httpContext), request.Reader);
        Func<HttpContext, BorrowRequest, NoUser, CancellationToken, Task<BorrowBook>> toCommandAsync = (httpContext, request, _, _) => Task.FromResult(new BorrowBook(BookOf(httpContext), request.Reader));

        Assert.Throws<ArgumentNullException>(() => ((IEndpointRouteBuilder)null!).MapCommand("POST", "/books", toCommand, BorrowBookDecider));
        Assert.Throws<ArgumentNullException>(() => application.MapCommand(null!, "/books", toCommand, BorrowBookDecider));
        Assert.Throws<ArgumentNullException>(() => application.MapCommand("POST", null!, toCommand, BorrowBookDecider));
        Assert.Throws<ArgumentNullException>(() => application.MapCommand("POST", "/books", (Func<HttpContext, BorrowRequest, NoUser, BorrowBook>)null!, BorrowBookDecider));
        Assert.Throws<ArgumentNullException>(() => application.MapCommand("POST", "/books", toCommand, (Decider<BorrowBook, Book>)null!));

        Assert.Throws<ArgumentNullException>(() => ((IEndpointRouteBuilder)null!).MapCommand("POST", "/books", toCommandAsync, BorrowBookDecider));
        Assert.Throws<ArgumentNullException>(() => application.MapCommand(null!, "/books", toCommandAsync, BorrowBookDecider));
        Assert.Throws<ArgumentNullException>(() => application.MapCommand("POST", null!, toCommandAsync, BorrowBookDecider));
        Assert.Throws<ArgumentNullException>(() => application.MapCommand("POST", "/books", (Func<HttpContext, BorrowRequest, NoUser, CancellationToken, Task<BorrowBook>>)null!, BorrowBookDecider));
        Assert.Throws<ArgumentNullException>(() => application.MapCommand("POST", "/books", toCommandAsync, (Decider<BorrowBook, Book>)null!));
    }

    // A missing argument is the first mistake to name, since the other checks may depend on it.
    [Fact]
    public async Task RefusesNullBeforeAnythingElse()
    {
        await using var application = await StartAsync(_ => { });

        Assert.Throws<ArgumentNullException>(() => application.MapCommand("GET", "/books", (Func<HttpContext, BorrowRequest, NoUser, BorrowBook>)null!, BorrowBookDecider));
        Assert.Throws<ArgumentNullException>(() => application.MapCommand("POST", "/books", (Func<HttpContext, BorrowRequest, string, BorrowBook>)null!, BorrowBookDecider));
    }

    private string BookOf(HttpContext httpContext) => $"{_books}/{httpContext.Request.RouteValues["id"]}";

    private Task<WebApplication> StartAsync(Action<WebApplication> configure) =>
        TestApplication.StartAsync(configure, services =>
        {
            services.AddPublicHttpApi();
            services.AddSingleton(new Store(database.Client, Source));
        });

    private static async Task<HttpResponseMessage> SendAsync(WebApplication application, string method, string path, string body)
    {
        using var client = application.GetTestClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private async Task<List<Event>> ReadAsync(string subject)
    {
        return await database.Client
            .ReadEventsAsync(subject, new ReadEventsOptions(Recursive: false), TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    private static IReadOnlyList<FakeLogRecord> Logs(WebApplication application) =>
        application.Services.GetFakeLogCollector().GetSnapshot();
}
