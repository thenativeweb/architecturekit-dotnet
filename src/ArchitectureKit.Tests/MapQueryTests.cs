using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static ArchitectureKit.Tests.TestRequests;

namespace ArchitectureKit.Tests;

public class MapQueryTests
{
    private const string TaskResultText = "The result must not be a task, which would not be awaited; await it before answering with it.";

    private const string AsynchronousSequenceText = "The result must not be an asynchronous sequence, which cannot be encoded; collect it before answering with it, for example with ToListAsync.";

    private const string HttpResultText = "The result must not be an IResult, which would be encoded rather than executed; for another status code, throw the exception that stands for it, such as a NotFoundException.";

    private static readonly Func<FindBooks, CancellationToken, Task<IReadOnlyList<string>>> FindingBooks =
        (query, _) => Task.FromResult<IReadOnlyList<string>>([$"{query.Title} for {query.User}"]);

    // Queries need no store, so the application has none.
    [Fact]
    public async Task AnswersAQueryWithItsResult()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/books", (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"), FindingBooks));

        using var response = await SendAsync(application, "QUERY", "/books", """{"title":"Dune"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("no-store", response.Headers.NonValidated["Cache-Control"].ToString());
        Assert.False(response.Headers.Contains("Revision"));
        Assert.Null(response.Headers.ETag);
        Assert.Equal("[\"Dune for anyone\"]\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(Logs(application));
    }

    [Fact]
    public async Task TurnsTheRequestIntoAQueryAsynchronously()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery(
                "/books",
                async (HttpContext _, FindBooksRequest request, NoUser _, CancellationToken cancellationToken) =>
                {
                    await Task.Delay(1, cancellationToken);

                    return new FindBooks(request.Title, "anyone");
                },
                FindingBooks));

        using var response = await SendAsync(application, "QUERY", "/books", """{"title":"Dune"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[\"Dune for anyone\"]\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HandsTheRequestItsBodyAndItsUserToTheFunctionThatTurnsThemIntoAQuery()
    {
        await using var application = await TestApplication.StartAsync(
            endpoints => endpoints.MapQuery("/books/{shelf}", (HttpContext httpContext, FindBooksRequest request, string user) => new FindBooks($"{request.Title} on {httpContext.Request.RouteValues["shelf"]}", user), FindingBooks),
            services => services.AddHttpApi<string>((_, _) => Task.FromResult("golo")));

        using var response = await SendAsync(application, "QUERY", "/books/7", """{"title":"Dune"}""");

        Assert.Equal("[\"Dune on 7 for golo\"]\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AnswersARevisionedQueryWithItsRevisionAndItsTag()
    {
        var view = new FixedView("7");
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/books", (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"), FindingBooks, Reading.Revisioned(view)));

        using var response = await SendAsync(application, "QUERY", "/books", """{"title":"Dune"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("private, no-cache", response.Headers.NonValidated["Cache-Control"].ToString());
        Assert.Equal(["7"], response.Headers.GetValues("Revision"));
        Assert.StartsWith("\"7-", response.Headers.ETag?.Tag, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnswersAnUnchangedAnswerWithoutItsBody()
    {
        var view = new FixedView("7");
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/books", (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"), FindingBooks, Reading.Revisioned(view)));
        using var first = await SendAsync(application, "QUERY", "/books", """{"title":"Dune"}""");
        var tag = first.Headers.ETag?.Tag ?? throw new InvalidOperationException("The answer has no tag.");

        using var unchanged = await SendAsync(application, "QUERY", "/books", """{"title":"Dune"}""", ("If-None-Match", tag));
        using var otherQuery = await SendAsync(application, "QUERY", "/books", """{"title":"Emma"}""", ("If-None-Match", tag));
        view.Revision = "8";
        using var changed = await SendAsync(application, "QUERY", "/books", """{"title":"Dune"}""", ("If-None-Match", tag));

        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Equal(tag, unchanged.Headers.ETag?.Tag);
        Assert.Equal(["7"], unchanged.Headers.GetValues("Revision"));
        Assert.Empty(await unchanged.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.OK, otherQuery.StatusCode);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(["8"], changed.Headers.GetValues("Revision"));
    }

    [Fact]
    public async Task WaitsForTheRevisionThatTheCallerNames()
    {
        var view = new FixedView("8");
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/books", (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"), FindingBooks, Reading.Awaiting(view)));

        using var response = await SendAsync(application, "QUERY", "/books", """{"title":"Dune"}""", ("Wait-For-Revision", "8"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["8"], view.Asked);
        Assert.Equal("no-store", response.Headers.NonValidated["Cache-Control"].ToString());
    }

    // A query without a reading reads no view, so it has no revision to wait for, nor one to
    // answer with, whatever the caller waits for.
    [Fact]
    public async Task AnswersAQueryWithoutAReadingWithoutARevisionAlsoIfTheCallerWaitsForOne()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/books", (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"), FindingBooks));

        using var response = await SendAsync(application, "QUERY", "/books", """{"title":"Dune"}""", ("Wait-For-Revision", "99"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Revision"));
        Assert.Null(response.Headers.ETag);
        Assert.Equal("[\"Dune for anyone\"]\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    // The builder of the endpoint is returned, so that the endpoint can be named, authorized, or
    // described further, as any other one.
    [Fact]
    public async Task ReturnsTheBuilderOfTheEndpoint()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/books", (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"), FindingBooks)
                .WithName("FindBooks"));

        var endpoint = Assert.Single(application.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>());
        Assert.Equal("FindBooks", endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName);
        Assert.Equal(["QUERY"], endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods);
    }

    // A query whose user cannot be determined would fail on every request, so it fails when it is
    // mapped, with the text that determining the user fails with.
    [Fact]
    public async Task RefusesAUserThatNoFunctionDetermines()
    {
        await using var application = await TestApplication.StartAsync(_ => { });

        var exception = Assert.Throws<InvalidOperationException>(() =>
            application.MapQuery("/books", (HttpContext _, FindBooksRequest request, string user) => new FindBooks(request.Title, user), FindingBooks));

        Assert.Equal(
            "The HTTP API has no function that determines a user of type 'System.String'; register one with AddHttpApi, or with AddPublicHttpApi for an application without users.",
            exception.Message);
    }

    // An asynchronous function that returns a task without awaiting it, as here, has the task as
    // its result, which would be encoded rather than awaited, and send its internals to the caller,
    // so it fails when it is mapped. Neither CS1998, which the SDK of .NET 10 has dropped, nor
    // IDE0390, which is off by default, warns about it.
    [Fact]
    public async Task RefusesATaskAsTheResult()
    {
        await using var application = await StartAsync(_ => { });
        Func<HttpContext, FindBooksRequest, NoUser, FindBooks> toQuery = (_, request, _) => new FindBooks(request.Title, "anyone");
        Func<HttpContext, FindBooksRequest, NoUser, CancellationToken, Task<FindBooks>> toQueryAsync = (_, request, _, _) => Task.FromResult(new FindBooks(request.Title, "anyone"));

        var exception = Assert.Throws<ArgumentException>(() =>
            application.MapQuery("/books", toQuery, async (FindBooks query, CancellationToken cancellationToken) => FindingBooks(query, cancellationToken)));
        var exceptionOfAsynchronous = Assert.Throws<ArgumentException>(() =>
            application.MapQuery("/books", toQueryAsync, async (FindBooks query, CancellationToken cancellationToken) => FindingBooks(query, cancellationToken)));

        foreach (var refused in new[] { exception, exceptionOfAsynchronous })
        {
            Assert.Equal("answer", refused.ParamName);
            Assert.Equal("The result must not be a task, which would not be awaited; await it before answering with it. (Parameter 'answer')", refused.Message);
        }
    }

    // A task that is configured, as CA2007 asks for, or the one of Task.Yield, is a task as well,
    // written another way. The tests configure with true, which gives the same types as false,
    // since xUnit1030 refuses false in a test.
    [Theory]
    [InlineData("a task without a result")]
    [InlineData("a value task")]
    [InlineData("a value task without a result")]
    [InlineData("a configured task")]
    [InlineData("a configured task without a result")]
    [InlineData("a configured value task")]
    [InlineData("a configured value task without a result")]
    [InlineData("a yield")]
    public async Task RefusesEveryKindOfTaskAsTheResult(string result)
    {
        await using var application = await StartAsync(_ => { });

        var exception = result switch
        {
            "a task without a result" => Refuse(Task.CompletedTask),
            "a value task" => Refuse(new ValueTask<int>(1)),
            "a value task without a result" => Refuse(ValueTask.CompletedTask),
            "a configured task" => Refuse(Task.FromResult(1).ConfigureAwait(true)),
            "a configured task without a result" => Refuse(Task.CompletedTask.ConfigureAwait(true)),
            "a configured value task" => Refuse(new ValueTask<int>(1).ConfigureAwait(true)),
            "a configured value task without a result" => Refuse(ValueTask.CompletedTask.ConfigureAwait(true)),
            _ => Refuse(Task.Yield()),
        };

        Assert.Equal("answer", exception.ParamName);
        Assert.Equal($"{TaskResultText} (Parameter 'answer')", exception.Message);

        ArgumentException Refuse<TResult>(TResult value) =>
            Assert.Throws<ArgumentException>(() =>
                application.MapQuery("/books", (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"), (FindBooks _, CancellationToken _) => Task.FromResult(value)));
    }

    // A task behind a declared type of object is only seen when the query is answered, which it is
    // then with 500, as a result that cannot be encoded.
    [Fact]
    public async Task AnswersATaskBehindObjectAsTheResultWith500()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery(
                "/books",
                (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"),
                (FindBooks query, CancellationToken cancellationToken) => Task.FromResult<object>(FindingBooks(query, cancellationToken))));

        using var response = await SendAsync(application, "QUERY", "/books", """{"title":"Dune"}""");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        var entry = Assert.Single(Logs(application));
        Assert.Equal(100, entry.Id.Id);
        Assert.Equal("The result must not be a task, which would not be awaited; await it before answering with it.", entry.Exception?.Message);
    }

    // An asynchronous sequence cannot be encoded, since the result is encoded in full before
    // anything is written, and one that is configured would be encoded as an empty object, so it
    // fails when it is mapped, as a task does, whether its type is the interface, configured, or a
    // type that is one.
    [Theory]
    [InlineData("an asynchronous sequence")]
    [InlineData("a configured asynchronous sequence")]
    [InlineData("a type that is an asynchronous sequence")]
    public async Task RefusesAnAsynchronousSequenceAsTheResult(string result)
    {
        await using var application = await StartAsync(_ => { });

        var exception = result switch
        {
            "an asynchronous sequence" => Refuse(AsyncEnumerable.Empty<string>()),
            "a configured asynchronous sequence" => Refuse(AsyncEnumerable.Empty<string>().ConfigureAwait(true)),
            _ => Refuse(new Shelf()),
        };

        Assert.Equal("answer", exception.ParamName);
        Assert.Equal($"{AsynchronousSequenceText} (Parameter 'answer')", exception.Message);

        ArgumentException Refuse<TResult>(TResult value) =>
            Assert.Throws<ArgumentException>(() =>
                application.MapQuery("/books", (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"), (FindBooks _, CancellationToken _) => Task.FromResult(value)));
    }

    // An asynchronous sequence behind a declared type of object is only seen when the query is
    // answered, which it is then with 500, as a result that cannot be encoded.
    [Fact]
    public async Task AnswersAnAsynchronousSequenceBehindObjectAsTheResultWith500()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery(
                "/books",
                (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"),
                (FindBooks _, CancellationToken _) => Task.FromResult<object>(AsyncEnumerable.Range(1, 3))));

        using var response = await SendAsync(application, "QUERY", "/books", """{"title":"Dune"}""");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        var entry = Assert.Single(Logs(application));
        Assert.Equal(100, entry.Id.Id);
        Assert.Equal(AsynchronousSequenceText, entry.Exception?.Message);
    }

    // An IResult of ASP.NET Core, such as the one of Results.NotFound, would be encoded as JSON
    // rather than executed, so that the caller would get 200 and the internals of the result, so it
    // fails when it is mapped, as a task does. For another status code, the kit has its exceptions.
    [Theory]
    [InlineData("an IResult")]
    [InlineData("a typed result")]
    [InlineData("a union of results")]
    public async Task RefusesAnIResultAsTheResult(string result)
    {
        await using var application = await StartAsync(_ => { });

        var exception = result switch
        {
            "an IResult" => Refuse(Results.NotFound()),
            "a typed result" => Refuse(TypedResults.Ok("Dune")),
            _ => Refuse<Results<Ok<string>, NotFound>>(TypedResults.NotFound()),
        };

        Assert.Equal("answer", exception.ParamName);
        Assert.Equal($"{HttpResultText} (Parameter 'answer')", exception.Message);

        ArgumentException Refuse<TResult>(TResult value) =>
            Assert.Throws<ArgumentException>(() =>
                application.MapQuery("/books", (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"), (FindBooks _, CancellationToken _) => Task.FromResult(value)));
    }

    // An IResult behind a declared type of object is only seen when the query is answered, which it
    // is then with 500, as a result that cannot be encoded.
    [Fact]
    public async Task AnswersAnIResultBehindObjectAsTheResultWith500()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery(
                "/books",
                (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"),
                (FindBooks _, CancellationToken _) => Task.FromResult<object>(Results.NotFound())));

        using var response = await SendAsync(application, "QUERY", "/books", """{"title":"Dune"}""");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        var entry = Assert.Single(Logs(application));
        Assert.Equal(100, entry.Id.Id);
        Assert.Equal(HttpResultText, entry.Exception?.Message);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesNull()
    {
        await using var application = await StartAsync(_ => { });
        Func<HttpContext, FindBooksRequest, NoUser, FindBooks> toQuery = (_, request, _) => new FindBooks(request.Title, "anyone");
        Func<HttpContext, FindBooksRequest, NoUser, CancellationToken, Task<FindBooks>> toQueryAsync = (_, request, _, _) => Task.FromResult(new FindBooks(request.Title, "anyone"));

        Assert.Throws<ArgumentNullException>(() => ((IEndpointRouteBuilder)null!).MapQuery("/books", toQuery, FindingBooks));
        Assert.Throws<ArgumentNullException>(() => application.MapQuery(null!, toQuery, FindingBooks));
        Assert.Throws<ArgumentNullException>(() => application.MapQuery("/books", (Func<HttpContext, FindBooksRequest, NoUser, FindBooks>)null!, FindingBooks));
        Assert.Throws<ArgumentNullException>(() => application.MapQuery("/books", toQuery, (Func<FindBooks, CancellationToken, Task<int>>)null!));

        Assert.Throws<ArgumentNullException>(() => ((IEndpointRouteBuilder)null!).MapQuery("/books", toQueryAsync, FindingBooks));
        Assert.Throws<ArgumentNullException>(() => application.MapQuery(null!, toQueryAsync, FindingBooks));
        Assert.Throws<ArgumentNullException>(() => application.MapQuery("/books", (Func<HttpContext, FindBooksRequest, NoUser, CancellationToken, Task<FindBooks>>)null!, FindingBooks));
        Assert.Throws<ArgumentNullException>(() => application.MapQuery("/books", toQueryAsync, (Func<FindBooks, CancellationToken, Task<int>>)null!));
    }

    // A missing argument is the first mistake to name, before a user that no function determines.
    [Fact]
    public async Task RefusesNullBeforeAnythingElse()
    {
        await using var application = await StartAsync(_ => { });

        Assert.Throws<ArgumentNullException>(() => application.MapQuery("/books", (Func<HttpContext, FindBooksRequest, string, FindBooks>)null!, FindingBooks));
    }

    private static Task<WebApplication> StartAsync(Action<WebApplication> configure) =>
        TestApplication.StartAsync(configure, services => services.AddPublicHttpApi());

    public sealed record FindBooksRequest(string Title);

    public sealed record FindBooks(string Title, string User);

    // A view at a revision that a test sets, which has reached every revision that it is asked for.
    private sealed class FixedView(string? revision) : IRevisioned
    {
        public string? Revision { get; set; } = revision;

        public List<string?> Asked { get; } = [];

        public Task<string?> GetRevisionAsync(CancellationToken cancellationToken = default) => Task.FromResult(Revision);

        public Task WaitForAsync(string? revision, CancellationToken cancellationToken = default)
        {
            Asked.Add(revision);

            return Task.CompletedTask;
        }
    }

    private sealed class Shelf : IAsyncEnumerable<string>
    {
        public IAsyncEnumerator<string> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            AsyncEnumerable.Empty<string>().GetAsyncEnumerator(cancellationToken);
    }
}
