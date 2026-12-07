using System;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ArchitectureKit.Tests;

public class UserOfTests
{
    private sealed record User(string UserId);

    private sealed record Librarian(string Name);

    private static Task<User> UserFrom(HttpContext httpContext, CancellationToken cancellationToken)
    {
        var userId = httpContext.Request.Headers["X-User"].ToString();
        if (userId.Length == 0)
        {
            throw new UnauthorizedException();
        }

        return Task.FromResult(new User(userId));
    }

    private static Exchange ExchangeFailingWith(Exception exception) =>
        new(configureServices: services => services.AddHttpApi<User>((_, _) => Task.FromException<User>(exception)));

    [Fact]
    public void RefusesNullForTheServicesOrTheFunctionThatDeterminesTheUser()
    {
        Assert.Throws<ArgumentNullException>("services", () => HttpApiServiceCollectionExtensions.AddHttpApi<User>(null!, UserFrom));
        Assert.Throws<ArgumentNullException>("userFrom", () => new ServiceCollection().AddHttpApi<User>(null!));
        Assert.Throws<ArgumentNullException>("services", () => HttpApiServiceCollectionExtensions.AddPublicHttpApi(null!));
    }

    [Fact]
    public void RefusesASecondFunctionThatDeterminesAUserOfTheSameType()
    {
        var services = new ServiceCollection().AddHttpApi<User>(UserFrom);

        var exception = Assert.Throws<InvalidOperationException>(() => services.AddHttpApi<User>(UserFrom));
        Assert.Equal("The HTTP API already has a function that determines a user of type 'ArchitectureKit.Tests.UserOfTests.User'.", exception.Message);

        // A user of another type is determined in another way, so it may have a function of its own.
        services.AddHttpApi<Librarian>((_, _) => Task.FromResult(new Librarian("Jane")));
    }

    [Fact]
    public void RefusesToRegisterAPublicApiTwice()
    {
        var services = new ServiceCollection().AddPublicHttpApi();

        var exception = Assert.Throws<InvalidOperationException>(() => services.AddPublicHttpApi());
        Assert.Equal("The HTTP API already has a function that determines a user of type 'ArchitectureKit.AspNetCore.NoUser'.", exception.Message);
    }

    [Fact]
    public async Task DeterminesTheCallerForYourOwnHandlers()
    {
        var known = new Exchange(configureServices: services => services.AddHttpApi<User>(UserFrom));
        known.HttpContext.Request.Headers["X-User"] = "golo";

        var user = await HttpApi.UserOfAsync<User>(known.HttpContext);

        Assert.Equal(new User("golo"), user);

        // An unknown caller comes back as 401, exactly as on a route that the kit wires up.
        var unknown = new Exchange(configureServices: services => services.AddHttpApi<User>(UserFrom));

        var exception = await Assert.ThrowsAsync<UnauthorizedException>(() => HttpApi.UserOfAsync<User>(unknown.HttpContext));
        Assert.Equal(401, HttpApi.StatusFor(exception));
    }

    [Fact]
    public async Task HandsTheEndOfTheRequestToTheFunctionThatDeterminesTheUser()
    {
        var handedOver = CancellationToken.None;
        var exchange = new Exchange(configureServices: services => services.AddHttpApi<User>((_, cancellationToken) =>
        {
            handedOver = cancellationToken;

            return Task.FromResult(new User("golo"));
        }));
        using var requestAborted = new CancellationTokenSource();
        exchange.HttpContext.RequestAborted = requestAborted.Token;

        await HttpApi.UserOfAsync<User>(exchange.HttpContext);

        Assert.Equal(requestAborted.Token, handedOver);
    }

    [Fact]
    public async Task DeterminesNoUserForAPublicApi()
    {
        var exchange = new Exchange(configureServices: services => services.AddPublicHttpApi());

        var user = await HttpApi.UserOfAsync<NoUser>(exchange.HttpContext);

        Assert.Equal(default, user);
    }

    [Fact]
    public async Task SaysThatNoFunctionDeterminesAUserOfTheType()
    {
        var exchange = new Exchange(configureServices: services => services.AddHttpApi<Librarian>((_, _) => Task.FromResult(new Librarian("Jane"))));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => HttpApi.UserOfAsync<User>(exchange.HttpContext));

        Assert.Equal(
            "The HTTP API has no function that determines a user of type 'ArchitectureKit.Tests.UserOfTests.User'; register one with AddHttpApi, or with AddPublicHttpApi for an application without users.",
            exception.Message);
    }

    [Fact]
    public async Task RefusesNullForTheRequest()
    {
        await Assert.ThrowsAsync<ArgumentNullException>("httpContext", () => HttpApi.UserOfAsync<User>(null!));
    }

    // An exception of the function that determines the user keeps its status, and is no 401 unless
    // the function says so, so that a session store that is down is answered with 503, rather than
    // by sending the caller off to sign in again, and an exception without a category is a
    // programming error, which is answered with 500.
    public static TheoryData<string, Exception, int> Failures => new()
    {
        { "without a category", new InvalidOperationException("The token has expired."), 500 },
        { "that is unauthorized", new UnauthorizedException("The token has expired."), 401 },
        { "that is transient", new TransientException("The session store is down."), 503 },
        { "that is transient, but wrapped as unauthorized", new UnauthorizedException("The session store is down.", new TransientException("The session store is down.")), 401 },
        { "that is forbidden", new ForbiddenException("The account is locked."), 403 },
        { "that is permanent", new PermanentException("The session key is missing."), 500 },
        { "that is unverified", new UnverifiedException("The session is forged."), 500 },
        { "whose outcome is unknown", new OutcomeUnknownException("The outcome of writing '/sessions/23' is unknown."), 500 },
        { "of a view that did not catch up", NotCaughtUpException.TimedOut(TimeSpan.FromSeconds(5)), 500 },
        { "of the domain", new DomainException("The reader is suspended."), 422 },
        { "that is not a revision", new NotARevisionException("abc"), 400 },
        { "that is not a revision, but permanent", new PermanentException("The session holds a broken ID.", new NotARevisionException("abc")), 500 },
        { "because the caller went away", new OperationCanceledException(), 499 },
        { "because the deadline ran out", new TimeoutException(), 503 },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task HandsBackAnExceptionOfTheFunctionThatDeterminesTheUserAsItIs(string label, Exception failure, int status)
    {
        var exchange = ExchangeFailingWith(failure);

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => HttpApi.UserOfAsync<User>(exchange.HttpContext));

        Assert.True(ReferenceEquals(failure, exception), $"The exception {label} has to come back as it is.");
        Assert.Equal(status, HttpApi.StatusFor(exception));
    }

    // Neither a command nor a query has run yet, so the request has no outcome, and its answer must
    // not say that it may have succeeded, or that it has.
    [Fact]
    public async Task MarksAnUnknownOutcomeAndAViewThatDidNotCatchUpAsComingBeforeRunning()
    {
        foreach (var failure in new Exception[] { new OutcomeUnknownException(), NotCaughtUpException.TimedOut(TimeSpan.FromSeconds(5)) })
        {
            var exchange = ExchangeFailingWith(failure);

            var exception = await Assert.ThrowsAnyAsync<Exception>(() => HttpApi.UserOfAsync<User>(exchange.HttpContext));
            await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

            Assert.Same(failure, exception);
            Assert.Equal(500, exchange.Status);
            Assert.Equal("An internal server error occurred.", exchange.Message);
        }
    }

    [Fact]
    public async Task KeepsTheExceptionThatAnUnauthorizedExceptionOfTheFunctionWraps()
    {
        var expired = new InvalidOperationException("The token expired at 2026-10-01T12:00:00Z.");
        var exchange = ExchangeFailingWith(new UnauthorizedException("The token has expired.", expired));

        var exception = await Assert.ThrowsAsync<UnauthorizedException>(() => HttpApi.UserOfAsync<User>(exchange.HttpContext));

        Assert.Same(expired, exception.InnerException);
    }
}
