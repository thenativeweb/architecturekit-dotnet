using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ArchitectureKit.Tests;

public class AskTests
{
    private static readonly Func<FindBooks, CancellationToken, Task<IReadOnlyList<string>>> FindingBooks =
        (query, _) => Task.FromResult<IReadOnlyList<string>>([$"{query.Title} for {query.User}"]);

    // Queries need no store, so none is registered.
    [Fact]
    public async Task AnswersTheQueryThatTheRequestIsTurnedInto()
    {
        var exchange = Finding("""{"title":"Dune"}""");

        var result = await HttpApi.AskAsync(
            exchange.HttpContext,
            (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"),
            FindingBooks);

        Assert.Equal(["Dune for anyone"], result);
    }

    [Fact]
    public async Task TurnsTheRequestIntoAQueryAsynchronously()
    {
        var exchange = Finding("""{"title":"Dune"}""");
        using var aborting = new CancellationTokenSource();
        exchange.HttpContext.RequestAborted = aborting.Token;
        CancellationToken? received = null;

        var result = await HttpApi.AskAsync(
            exchange.HttpContext,
            async (HttpContext _, FindBooksRequest request, NoUser _, CancellationToken cancellationToken) =>
            {
                received = cancellationToken;
                await Task.Yield();

                return new FindBooks(request.Title, "anyone");
            },
            FindingBooks);

        Assert.Equal(["Dune for anyone"], result);
        Assert.Equal(aborting.Token, received);
    }

    [Fact]
    public async Task HandsTheAnswerTheQueryAndTheTokenOfTheRequest()
    {
        var exchange = Finding("""{"title":"Dune"}""");
        using var aborting = new CancellationTokenSource();
        exchange.HttpContext.RequestAborted = aborting.Token;
        (FindBooks Query, CancellationToken Token)? received = null;

        await HttpApi.AskAsync(
            exchange.HttpContext,
            (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"),
            (FindBooks query, CancellationToken cancellationToken) =>
            {
                received = (query, cancellationToken);

                return Task.FromResult(0);
            });

        Assert.Equal(new FindBooks("Dune", "anyone"), received?.Query);
        Assert.Equal(aborting.Token, received?.Token);
    }

    [Fact]
    public async Task HandsTheRequestItsBodyAndItsUserToTheFunctionThatTurnsThemIntoAQuery()
    {
        var exchange = new Exchange("QUERY", "/books", services => services.AddHttpApi<string>((_, _) => Task.FromResult("golo")))
            .WithBody("application/json", """{"title":"Dune"}""");
        (HttpContext HttpContext, FindBooksRequest Request, string User)? received = null;

        var result = await HttpApi.AskAsync(
            exchange.HttpContext,
            (HttpContext httpContext, FindBooksRequest request, string user) =>
            {
                received = (httpContext, request, user);

                return new FindBooks(request.Title, user);
            },
            FindingBooks);

        Assert.Same(exchange.HttpContext, received?.HttpContext);
        Assert.Equal(new FindBooksRequest("Dune"), received?.Request);
        Assert.Equal("golo", received?.User);
        Assert.Equal(["Dune for golo"], result);
    }

    // Unlike a query route, a handler of the application may answer with any method, such as GET for
    // a download that a browser starts.
    [Fact]
    public async Task AnswersWithAnyMethod()
    {
        var exchange = new Exchange("GET", "/books", services => services.AddPublicHttpApi());

        var result = await HttpApi.AskAsync(
            exchange.HttpContext,
            (HttpContext _, NoBody _, NoUser _) => new FindBooks("Dune", "anyone"),
            FindingBooks);

        Assert.Equal(["Dune for anyone"], result);
    }

    // The user comes first, so that a caller who is not allowed in learns nothing about the body.
    [Fact]
    public async Task DeterminesTheUserBeforeTheBody()
    {
        var exchange = new Exchange("QUERY", "/books", services => services.AddHttpApi<string>((_, _) => throw new UnauthorizedException("The token has expired.")))
            .WithBody("text/plain", "not even JSON");

        var exception = await Assert.ThrowsAsync<UnauthorizedException>(() =>
            HttpApi.AskAsync(
                exchange.HttpContext,
                (HttpContext _, FindBooksRequest _, string _) => throw new InvalidOperationException("The request must not be turned into a query."),
                FindingBooks));

        Assert.Equal("The token has expired.", exception.Message);
    }

    [Fact]
    public async Task ReadsTheBodyBeforeTurningTheRequestIntoAQuery()
    {
        var exchange = Finding("""{"title":42}""");

        var exception = await Assert.ThrowsAsync<MalformedRequestException>(() =>
            HttpApi.AskAsync(
                exchange.HttpContext,
                (HttpContext _, FindBooksRequest _, NoUser _) => throw new InvalidOperationException("The request must not be turned into a query."),
                FindingBooks));

        Assert.Equal("The field 'title' must be a string.", exception.Message);
    }

    [Fact]
    public async Task TurnsTheRequestIntoAQueryBeforeAnsweringIt()
    {
        var exchange = Finding("""{"title":"Dune"}""");
        var failure = new MalformedRequestException("The title must not be empty.");
        Func<HttpContext, FindBooksRequest, NoUser, FindBooks> toQuery = (_, _, _) => throw failure;
        Func<FindBooks, CancellationToken, Task<int>> answer = (_, _) => throw new InvalidOperationException("The query must not be answered.");

        var exception = await Assert.ThrowsAsync<MalformedRequestException>(() => HttpApi.AskAsync(exchange.HttpContext, toQuery, answer));

        Assert.Same(failure, exception);
    }

    // The failure comes back as it is, rather than wrapped, so that a catch of the application
    // matches it, and its status is the one of its kind.
    [Theory]
    [MemberData(nameof(ExampleFailures.WithTheirStatus), MemberType = typeof(ExampleFailures))]
    public async Task FailsWithTheFailureOfTurningTheRequestIntoAQueryAsItIs(string failure, int status)
    {
        var exchange = Finding("""{"title":"Dune"}""");
        var exception = ExampleFailures.Of(failure);

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() =>
            HttpApi.AskAsync(exchange.HttpContext, (HttpContext _, FindBooksRequest _, NoUser _) => throw exception, FindingBooks));

        Assert.Same(exception, thrown);
        Assert.Equal(status, HttpApi.StatusFor(thrown));
    }

    // The same holds for a failure of answering the query, such as a NoItemsException of a query
    // that expects one item.
    [Theory]
    [MemberData(nameof(ExampleFailures.WithTheirStatus), MemberType = typeof(ExampleFailures))]
    public async Task FailsWithTheFailureOfAnsweringTheQueryAsItIs(string failure, int status)
    {
        var exchange = Finding("""{"title":"Dune"}""");
        var exception = ExampleFailures.Of(failure);

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() =>
            HttpApi.AskAsync(
                exchange.HttpContext,
                (HttpContext _, FindBooksRequest request, NoUser _) => new FindBooks(request.Title, "anyone"),
                (FindBooks _, CancellationToken _) => Task.FromException<int>(exception)));

        Assert.Same(exception, thrown);
        Assert.Equal(status, HttpApi.StatusFor(thrown));
    }

    // An unknown outcome, or a view that did not catch up, before the query ran keeps its type and
    // its text, and is answered as any other internal failure.
    [Theory]
    [InlineData("outcome unknown")]
    [InlineData("not caught up")]
    public async Task AnswersAFailureOfTurningTheRequestIntoAQueryAsAnInternalFailure(string failure)
    {
        var exchange = Finding("""{"title":"Dune"}""");
        var exception = ExampleFailures.Of(failure);

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() =>
            HttpApi.AskAsync(exchange.HttpContext, (HttpContext _, FindBooksRequest _, NoUser _) => throw exception, FindingBooks));
        await HttpApi.RespondErrorAsync(exchange.HttpContext, thrown);

        Assert.Same(exception, thrown);
        Assert.Equal(500, exchange.Status);
        Assert.Equal("An internal server error occurred.", exchange.Message);
        Assert.Same(exception, Assert.Single(exchange.Logs, log => log.Id.Id == 100).Exception);
    }

    // Without a function for the user, the request cannot be answered, whoever sends it, which is a
    // mistake of the application.
    [Fact]
    public async Task FailsWithoutAFunctionThatDeterminesTheUser()
    {
        var exchange = new Exchange("QUERY", "/books").WithBody("application/json", """{"title":"Dune"}""");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            HttpApi.AskAsync(exchange.HttpContext, (HttpContext _, FindBooksRequest request, string user) => new FindBooks(request.Title, user), FindingBooks));

        Assert.Equal(
            "The HTTP API has no function that determines a user of type 'System.String'; register one with AddHttpApi, or with AddPublicHttpApi for an application without users.",
            exception.Message);
    }

    // A missing argument is named before the user is determined, and answered as the mistake it is,
    // rather than as a failure that it caused later.
    [Fact]
    public async Task RefusesNullBeforeDeterminingTheUser()
    {
        var exchange = new Exchange("QUERY", "/books").WithBody("application/json", """{"title":"Dune"}""");

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            HttpApi.AskAsync(exchange.HttpContext, (Func<HttpContext, FindBooksRequest, string, FindBooks>)null!, FindingBooks));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            HttpApi.AskAsync(exchange.HttpContext, (HttpContext _, FindBooksRequest request, string user) => new FindBooks(request.Title, user), (Func<FindBooks, CancellationToken, Task<int>>)null!));
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesNull()
    {
        var httpContext = Finding("{}").HttpContext;
        Func<HttpContext, FindBooksRequest, NoUser, FindBooks> toQuery = (_, request, _) => new FindBooks(request.Title, "anyone");
        Func<HttpContext, FindBooksRequest, NoUser, CancellationToken, Task<FindBooks>> toQueryAsync = (_, request, _, _) => Task.FromResult(new FindBooks(request.Title, "anyone"));

        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.AskAsync(null!, toQuery, FindingBooks));
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.AskAsync(httpContext, (Func<HttpContext, FindBooksRequest, NoUser, FindBooks>)null!, FindingBooks));
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.AskAsync(httpContext, toQuery, (Func<FindBooks, CancellationToken, Task<int>>)null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.AskAsync(null!, toQueryAsync, FindingBooks));
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.AskAsync(httpContext, (Func<HttpContext, FindBooksRequest, NoUser, CancellationToken, Task<FindBooks>>)null!, FindingBooks));
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.AskAsync(httpContext, toQueryAsync, (Func<FindBooks, CancellationToken, Task<int>>)null!));
    }

    private static Exchange Finding(string body) =>
        new Exchange("QUERY", "/books", services => services.AddPublicHttpApi())
            .WithBody("application/json", body);

    public sealed record FindBooksRequest(string Title);

    public sealed record FindBooks(string Title, string User);
}
