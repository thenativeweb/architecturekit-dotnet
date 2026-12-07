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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Xunit;

namespace ArchitectureKit.Tests;

public class MapQueryTests
{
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

    // A query is only ever asked with QUERY, which HTTP knows to change nothing, while it carries a
    // body, as GET does not. A request with any other method is answered by ASP.NET Core, which
    // names the method that the route takes.
    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task AnswersAQueryOnlyWithQuery(string method)
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/books", (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"), FindingBooks));

        using var response = await SendAsync(application, method, "/books", """{"title":"Dune"}""");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(["QUERY"], response.Content.Headers.Allow);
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

    // The user comes first, so that a caller who is not allowed in learns nothing about the body.
    [Fact]
    public async Task DeterminesTheUserBeforeTheBody()
    {
        await using var application = await TestApplication.StartAsync(
            endpoints => endpoints.MapQuery("/books", (HttpContext _, FindBooksRequest request, string user) => new FindBooks(request.Title, user), FindingBooks),
            services => services.AddHttpApi<string>((_, _) => throw new UnauthorizedException("The token has expired.")));

        using var response = await SendAsync(application, "QUERY", "/books", "not even JSON");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ReadsTheBodyBeforeTurningTheRequestIntoAQuery()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/books", (HttpContext _, FindBooksRequest _, NoUser _) => throw new InvalidOperationException("The request must not be turned into a query."), FindingBooks));

        using var response = await SendAsync(application, "QUERY", "/books", """{"title":42}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(MessageOf(application, "The field 'title' must be a string."), await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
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

    private static async Task<HttpResponseMessage> SendAsync(WebApplication application, string method, string path, string body, params (string Name, string Value)[] headers)
    {
        using var client = application.GetTestClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

        foreach (var (name, value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static string MessageOf(WebApplication application, string message) =>
        JsonSerializer.Serialize(new { message }, application.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions) + "\n";

    private static IReadOnlyList<FakeLogRecord> Logs(WebApplication application) =>
        application.Services.GetFakeLogCollector().GetSnapshot().Where(log => log.Category == "ArchitectureKit.AspNetCore.HttpApi").ToList();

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
}
