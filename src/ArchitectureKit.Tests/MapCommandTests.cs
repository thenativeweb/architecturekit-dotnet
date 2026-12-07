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
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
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

    private static readonly SubjectScheme BookScheme = new("/books/{id}");

    private static readonly Decider<BorrowBook, Book> NothingToDoDecider =
        Decider.For(BookState, (BorrowBook _, Book _) => []);

    private static readonly Decider<AcquireBook, Book> AcquireBookDecider =
        Decider.For(BookState, (AcquireBook _, Book _) => [new BookBorrowed("nobody")]);

    private static readonly Decider<ReturnBook, Book> ReturnBookDecider =
        Decider.For(BookState, (ReturnBook _, Book _) => [new BookBorrowed("nobody")]);

    private static readonly Decider<ShelveBook, Book> ShelveBookDecider =
        Decider.For(BookState, (ShelveBook _, Book _) => [new BookBorrowed("nobody")]);

    public sealed record AcquireRequest;

    public sealed record ReturnRequest(string EventId);

    public sealed record ShelveRequest(string Id);

    public sealed record AcquireBook(string Subject) : ICommand
    {
        public IReadOnlyList<Precondition> Preconditions => [Precondition.OnPristineSubject(Subject)];
    }

    public sealed record ReturnBook(string Subject, string EventId) : ICommand
    {
        public IReadOnlyList<Precondition> Preconditions => [Precondition.OnEventId(Subject, EventId)];
    }

    // Its subject is built from an ID that nobody checked, which is a mistake of the application.
    public sealed record ShelveBook(string Id) : ICommand
    {
        public string Subject => BookScheme.Build(Id);

        public IReadOnlyList<Precondition> Preconditions => [Precondition.OnStateRead()];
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

    [Fact]
    public async Task AnswersAnEmptyRevisionIfTheCommandWroteNothing()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand("POST", "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader), NothingToDoDecider));

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"revision":""}""" + "\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    // The details of a conflict, such as the subject that its precondition guarded, are logged, but
    // the caller is only told to read again.
    [Fact]
    public async Task AnswersAConflictWith409()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand("POST", "/books/{id}/acquire", (HttpContext httpContext, AcquireRequest _, NoUser _) => new AcquireBook(BookOf(httpContext)), AcquireBookDecider));

        using var first = await SendAsync(application, "POST", "/books/42/acquire", "{}");
        using var second = await SendAsync(application, "POST", "/books/42/acquire", "{}");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("""{"message":"The data has changed since it was read."}""" + "\n", await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var entry = Assert.Single(Logs(application));
        Assert.Equal(101, entry.Id.Id);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.IsType<ConflictException>(entry.Exception);
        Assert.Contains($"{_books}/42", entry.Exception.Message, StringComparison.Ordinal);
    }

    // A failure of the database is logged once, with its details, and the caller learns only that
    // the server failed.
    [Fact]
    public async Task AnswersAnUnreachableStoreWith503()
    {
        await using var application = await StartAsync(
            endpoints => endpoints.MapCommand("POST", "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader), BorrowBookDecider),
            new Store(new UnreachableDatabase().CreateClient(), Source));

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("""{"message":"An internal server error occurred."}""" + "\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var entry = Assert.Single(Logs(application));
        Assert.Equal(100, entry.Id.Id);
        Assert.Equal("The request POST '/books/{id}/borrow' failed and was answered with the status 503.", entry.Message);
        Assert.IsType<TransientException>(entry.Exception);
    }

    // The events may have been written, so the caller must not simply try again.
    [Fact]
    public async Task AnswersAnUnknownOutcomeOfTheCommand()
    {
        var fakeDatabase = new FakeDatabase(request => request.Path == FakeDatabase.ReadEventsPath
            ? FakeDatabase.Events([])
            : FakeDatabase.Status(HttpStatusCode.InternalServerError, "internal server error"));
        await using var application = await StartAsync(
            endpoints => endpoints.MapCommand("POST", "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader), BorrowBookDecider),
            new Store(fakeDatabase.CreateClient(), Source));

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("""{"message":"The request may have succeeded, but its outcome is unknown."}""" + "\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var entry = Assert.Single(Logs(application));
        Assert.Equal(100, entry.Id.Id);
        Assert.IsType<OutcomeUnknownException>(entry.Exception);
        Assert.Contains($"{_books}/42", entry.Exception.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string, int, string, int> FailuresOfTurningTheRequestIntoACommand => new()
    {
        { "without a status", 500, "An internal server error occurred.", 100 },
        { "malformed", 400, "The ID must not be empty.", 0 },
        { "unauthorized", 401, "The request is unauthorized.", 101 },
        { "forbidden", 403, "Only members may borrow books.", 0 },
        { "not found", 404, "The book 42 is unknown.", 0 },
        { "no items", 404, "The requested resource was not found.", 101 },
        { "not found with no items", 404, "The book 42 is unknown.", 0 },
        { "too large", 413, "The request body is too large, since at most 10 bytes are read.", 0 },
        { "no JSON", 415, "The request body must be JSON.", 0 },
        { "domain", 422, "The reader is suspended.", 0 },
        { "not a revision", 400, "The value 'abc' is not a revision, since a revision is a decimal number from 0 to 9223372036854775807.", 0 },
        { "permanent with not a revision", 500, "An internal server error occurred.", 100 },
        { "conflict", 409, "The data has changed since it was read.", 101 },
        { "transient", 503, "An internal server error occurred.", 100 },
        { "permanent", 500, "An internal server error occurred.", 100 },
        { "unverified", 500, "An internal server error occurred.", 100 },
        { "outcome unknown", 500, "An internal server error occurred.", 100 },
        { "not caught up", 500, "An internal server error occurred.", 100 },
        { "canceled", 503, "An internal server error occurred.", 100 },
        { "timed out", 503, "An internal server error occurred.", 100 },
    };

    // A failure of turning the request into a command is answered as any other failure, with the
    // status of the table, apart from an unknown outcome and a view that did not catch up, which
    // came before the command ran, and so say nothing about its outcome. A cancellation while the
    // caller is still there is a failure of the server.
    [Theory]
    [MemberData(nameof(FailuresOfTurningTheRequestIntoACommand))]
    public async Task AnswersAFailureOfTurningTheRequestIntoACommand(string failure, int status, string message, int logId)
    {
        var exception = FailureOf(failure);
        Func<HttpContext, BorrowRequest, NoUser, BorrowBook> toCommand = (_, _, _) => throw exception;
        await using var application = await StartAsync(endpoints => endpoints.MapCommand("POST", "/books/{id}/borrow", toCommand, BorrowBookDecider));

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(MessageOf(application, message), await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        if (logId == 0)
        {
            Assert.Empty(Logs(application));

            return;
        }

        var entry = Assert.Single(Logs(application));
        Assert.Equal(logId, entry.Id.Id);
        Assert.Same(exception, entry.Exception);
    }

    // The user function runs before the command as well, so an unknown outcome or a view that did
    // not catch up says nothing about the outcome of the command.
    [Theory]
    [InlineData("outcome unknown")]
    [InlineData("not caught up")]
    public async Task AnswersAFailureOfDeterminingTheUserBeforeTheCommandRanAsAnInternalFailure(string failure)
    {
        var exception = FailureOf(failure);
        await using var application = await TestApplication.StartAsync(
            application => application.MapCommand("POST", "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, string user) => new BorrowBook(BookOf(httpContext), user), BorrowBookDecider),
            services =>
            {
                services.AddHttpApi<string>((_, _) => throw exception);
                services.AddSingleton(new Store(database.Client, Source));
            });

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("""{"message":"An internal server error occurred."}""" + "\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Same(exception, Assert.Single(Logs(application), log => log.Id.Id == 100).Exception);
    }

    // The user comes first, so that a caller who is not allowed in learns nothing about the body.
    [Fact]
    public async Task RefusesAnUnknownCallerBeforeReadingTheBody()
    {
        var refusal = new UnauthorizedException("No user is given.");
        await using var application = await TestApplication.StartAsync(
            application => application.MapCommand("POST", "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, string user) => new BorrowBook(BookOf(httpContext), user), BorrowBookDecider),
            services =>
            {
                services.AddHttpApi<string>((_, _) => throw refusal);
                services.AddSingleton(new Store(database.Client, Source));
            });

        using var client = application.GetTestClient();
        using var content = new StringContent("not even JSON", Encoding.UTF8, "text/plain");
        using var response = await client.PostAsync(new Uri("/books/42/borrow", UriKind.Relative), content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("""{"message":"The request is unauthorized."}""" + "\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var entry = Assert.Single(Logs(application));
        Assert.Equal(101, entry.Id.Id);
        Assert.Equal("The request POST '/books/{id}/borrow' was refused with the status 401.", entry.Message);
        Assert.Same(refusal, entry.Exception);
    }

    // An ID that the caller hands over is checked before the database is asked, which the store
    // here could not answer.
    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("9223372036854775808")]
    public async Task AnswersAnEventIdThatIsNotARevisionWith400(string eventId)
    {
        await using var application = await StartAsync(
            endpoints => endpoints.MapCommand("POST", "/books/{id}/return", (HttpContext httpContext, ReturnRequest request, NoUser _) => new ReturnBook(BookOf(httpContext), request.EventId), ReturnBookDecider),
            new Store(new UnreachableDatabase().CreateClient(), Source));

        using var response = await SendAsync(application, "POST", "/books/42/return", JsonSerializer.Serialize(new { eventId }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            MessageOf(application, $"The value '{eventId}' is not a revision, since a revision is a decimal number from 0 to 9223372036854775807."),
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(Logs(application));
    }

    [Fact]
    public async Task TakesTheLargestRevisionAsAnEventId()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand("POST", "/books/{id}/return", (HttpContext httpContext, ReturnRequest request, NoUser _) => new ReturnBook(BookOf(httpContext), request.EventId), ReturnBookDecider));

        using var response = await SendAsync(application, "POST", "/books/42/return", """{"eventId":"9223372036854775807"}""");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    // An ID that cannot be part of a subject is a mistake of the application, which should have
    // checked it, with SubjectScheme.TryBuild or Check, and refused it with a
    // MalformedRequestException.
    [Fact]
    public async Task AnswersASubjectThatCannotBeBuiltWith500()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand("POST", "/books", (HttpContext _, ShelveRequest request, NoUser _) => new ShelveBook(request.Id), ShelveBookDecider));

        using var response = await SendAsync(application, "POST", "/books", """{"id":"a/b"}""");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("""{"message":"An internal server error occurred."}""" + "\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var entry = Assert.Single(Logs(application));
        Assert.Equal(100, entry.Id.Id);
        Assert.IsType<ArgumentException>(entry.Exception);
        Assert.Contains("get_Subject", entry.Exception.StackTrace, StringComparison.Ordinal);
    }

    // On a real server, the caller gets the answer as well, rather than a connection that is cut.
    [Fact]
    public async Task AnswersASubjectThatCannotBeBuiltWith500OnARealServer()
    {
        await using var application = await TestApplication.StartOnKestrelAsync(
            application => application.MapCommand("POST", "/books", (HttpContext _, ShelveRequest request, NoUser _) => new ShelveBook(request.Id), ShelveBookDecider),
            services =>
            {
                services.AddPublicHttpApi();
                services.AddSingleton(new Store(database.Client, Source));
            });

        using var client = new HttpClient { BaseAddress = new Uri(application.Urls.First()) };
        using var content = new StringContent("""{"id":"a/b"}""", Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(new Uri("/books", UriKind.Relative), content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    [Fact]
    public async Task TurnsAHeaderIntoACommand()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand("POST", "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), $"{request.Reader}-{httpContext.Request.Headers["Idempotency-Key"]}"), BorrowBookDecider));

        using var client = application.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/books/42/borrow") { Content = new StringContent("""{"reader":"jane"}""", Encoding.UTF8, "application/json") };
        request.Headers.Add("Idempotency-Key", "7");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("jane-7", Assert.Single(await ReadAsync($"{_books}/42")).Data.GetProperty("reader").GetString());
    }

    // A middleware may hand something to the command, such as the tenant it found.
    [Fact]
    public async Task TurnsWhatAMiddlewareFoundIntoACommand()
    {
        await using var application = await StartAsync(application =>
        {
            application.Use((httpContext, next) =>
            {
                httpContext.Items["tenant"] = "acme";

                return next(httpContext);
            });
            application.MapCommand("POST", "/books/{id}/borrow", (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), $"{httpContext.Items["tenant"]}-{request.Reader}"), BorrowBookDecider);
        });

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("acme-jane", Assert.Single(await ReadAsync($"{_books}/42")).Data.GetProperty("reader").GetString());
    }

    // The body need not be an object, and its type need not be one of the application.
    [Fact]
    public async Task TurnsABodyThatIsNoObjectIntoACommand()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand("POST", "/books/{id}/borrow", (HttpContext httpContext, DateTimeOffset due, NoUser _) => new BorrowBook(BookOf(httpContext), $"due on {due:yyyy-MM-dd}"), BorrowBookDecider));

        using var response = await SendAsync(application, "POST", "/books/42/borrow", "\"2026-10-24T09:00:00Z\"");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("due on 2026-10-24", Assert.Single(await ReadAsync($"{_books}/42")).Data.GetProperty("reader").GetString());
    }

    private static Exception FailureOf(string failure) => failure switch
    {
        "without a status" => new InvalidOperationException("The ID must not be empty."),
        "malformed" => new MalformedRequestException("The ID must not be empty."),
        "unauthorized" => new UnauthorizedException("No user is given."),
        "forbidden" => new ForbiddenException("Only members may borrow books."),
        "not found" => new NotFoundException("The book 42 is unknown."),
        "no items" => new NoItemsException("The query found no items."),
        "not found with no items" => new NotFoundException("The book 42 is unknown.", new NoItemsException("The query found no items.")),
        "too large" => new RequestTooLargeException("The request body is too large, since at most 10 bytes are read."),
        "no JSON" => new UnsupportedMediaTypeException("The request body must be JSON."),
        "domain" => new DomainException("The reader is suspended."),
        "not a revision" => new NotARevisionException("abc"),
        "permanent with not a revision" => new PermanentException("The stored revision is broken.", new NotARevisionException("abc")),
        "conflict" => new ConflictException("The subject '/books/42' has changed."),
        "transient" => new TransientException("redis://10.0.3.9 is down."),
        "permanent" => new PermanentException("The schema does not fit."),
        "unverified" => new UnverifiedException("The signature does not fit."),
        "outcome unknown" => new OutcomeUnknownException("The ID service did not answer."),
        "not caught up" => NotCaughtUpException.TimedOut(TimeSpan.FromMilliseconds(20)),
        "canceled" => new OperationCanceledException("The lookup was canceled."),
        _ => new TimeoutException("The lookup timed out."),
    };

    // The answer that a message is written with, escaped as the application escapes its JSON.
    private static string MessageOf(WebApplication application, string message) =>
        JsonSerializer.Serialize(new { message }, application.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions) + "\n";

    private string BookOf(HttpContext httpContext) => $"{_books}/{httpContext.Request.RouteValues["id"]}";

    private Task<WebApplication> StartAsync(Action<WebApplication> configure, Store? store = null) =>
        TestApplication.StartAsync(configure, services =>
        {
            services.AddPublicHttpApi();
            services.AddSingleton(store ?? new Store(database.Client, Source));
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
        application.Services.GetFakeLogCollector().GetSnapshot().Where(log => log.Category == "ArchitectureKit.AspNetCore.HttpApi").ToList();
}
