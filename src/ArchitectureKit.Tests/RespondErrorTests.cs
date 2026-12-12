using System;
using System.Linq;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using static ArchitectureKit.Tests.TestRequests;

namespace ArchitectureKit.Tests;

public class RespondErrorTests
{
    private const string OutcomeUnknownText = "The request may have succeeded, but its outcome is unknown.";

    private const string NotCaughtUpText = "The request succeeded, but its result is not visible yet.";

    private const string InternalText = "An internal server error occurred.";

    [Fact]
    public void ThrowsForAMissingContextOrException()
    {
        Assert.Throws<ArgumentNullException>(() => { _ = HttpApi.RespondErrorAsync(null!, new MalformedRequestException()); });
        Assert.Throws<ArgumentNullException>(() => { _ = HttpApi.RespondErrorAsync(new Exchange().HttpContext, null!); });
    }

    [Fact]
    public async Task AnswersInTheFormatOfTheKit()
    {
        var exchange = new Exchange();

        await HttpApi.RespondErrorAsync(exchange.HttpContext, new MalformedRequestException("The ID must not be empty."));

        Assert.Equal(400, exchange.Status);
        Assert.Equal("application/json", exchange.ContentType);
        Assert.Equal("no-store", exchange.CacheControl);
        Assert.Equal("{\"message\":\"The ID must not be empty.\"}\n", exchange.Body);
    }

    // A message is escaped as every other answer of the application is. ASP.NET Core escapes no
    // characters that are safe in JSON by default, since its answers are not embedded in HTML.
    [Fact]
    public async Task EscapesTheMessageAsTheJsonOptionsOfTheApplicationSay()
    {
        var byDefault = new Exchange();
        var strict = new Exchange(configureServices: services => services.Configure<JsonOptions>(options => options.SerializerOptions.Encoder = JavaScriptEncoder.Default));

        await HttpApi.RespondErrorAsync(byDefault.HttpContext, new ForbiddenException("Only <librarians> acquire 'books'."));
        await HttpApi.RespondErrorAsync(strict.HttpContext, new ForbiddenException("Only <librarians> acquire 'books'."));

        Assert.Equal("{\"message\":\"Only <librarians> acquire 'books'.\"}\n", byDefault.Body);
        Assert.Equal("{\"message\":\"Only \\u003Clibrarians\\u003E acquire \\u0027books\\u0027.\"}\n", strict.Body);
    }

    public static TheoryData<Exception, int> FailuresTheCallerCanFix => new()
    {
        { new MalformedRequestException("The ID must not be empty."), 400 },
        { new NotARevisionException("abc"), 400 },
        { new ForbiddenException("Only librarians acquire books."), 403 },
        { new NotFoundException("The book 42 is unknown."), 404 },
        { new RequestTooLargeException("At most 1 byte is read."), 413 },
        { new UnsupportedMediaTypeException("The body is text/plain, not application/json."), 415 },
        { new DomainException("The book 42 is already borrowed."), 422 },
        { new DomainException(), 422 },
    };

    [Theory]
    [MemberData(nameof(FailuresTheCallerCanFix))]
    public async Task AnswersAFailureTheCallerCanFixWithItsOwnTextWithoutLoggingIt(Exception exception, int status)
    {
        var exchange = new Exchange();

        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(status, exchange.Status);
        Assert.Equal(exception.Message, exchange.Message);
        Assert.Empty(exchange.Logs);
    }

    // Its details may name internals, such as the key a token failed to verify with, or the
    // subject a precondition guarded.
    public static TheoryData<Exception, int, string> Refusals => new()
    {
        { new UnauthorizedException("The token was signed with the key 'k1', which is unknown."), 401, "The request is unauthorized." },
        { new ConflictException("The subject '/notes/1' has changed."), 409, "The data has changed since it was read." },
        { new NoItemsException(), 404, "The requested resource was not found." },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task AnswersARefusalWithAFixedTextAndLogsTheDetailsAsInformation(Exception exception, int status, string message)
    {
        var exchange = new Exchange("POST", "/notes/{id}");

        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(status, exchange.Status);
        Assert.Equal(message, exchange.Message);

        var record = Assert.Single(exchange.Logs);
        Assert.Equal(LogLevel.Information, record.Level);
        Assert.Equal(101, record.Id.Id);
        Assert.Same(exception, record.Exception);
        Assert.Equal($"The request POST '/notes/{{id}}' was refused with the status {status}.", record.Message);
    }

    [Fact]
    public async Task AnswersAnUnknownOutcomeWith500AndAFixedTextOfItsOwnAndLogsTheFailureAsAnError()
    {
        var exchange = new Exchange();
        var exception = new OutcomeUnknownException("The outcome of writing to the subject '/notes/1' is unknown.");

        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(500, exchange.Status);
        Assert.Equal(OutcomeUnknownText, exchange.Message);
        AssertFailureLogged(exchange, exception, 500);
    }

    public static TheoryData<Exception, int> WithAStatusOfItsOwn => new()
    {
        { new UnauthorizedException(), 401 },
        { new ForbiddenException("Only librarians acquire books."), 403 },
        { new RequestTooLargeException("At most 1 byte is read."), 413 },
        { new UnsupportedMediaTypeException("The body is text/plain, not application/json."), 415 },
        { new MalformedRequestException("The ID must not be empty."), 400 },
        { new NotFoundException("The book 42 is unknown."), 404 },
        { new NoItemsException(), 404 },
        { new DomainException("The book 42 is already borrowed."), 422 },
    };

    [Theory]
    [MemberData(nameof(WithAStatusOfItsOwn))]
    public async Task AnswersAnUnknownOutcomeThatHasAStatusOfItsOwnAsWellAsThatStatus(Exception other, int status)
    {
        var unknown = new OutcomeUnknownException();

        foreach (var exception in new Exception[] { new AggregateException(other, unknown), new AggregateException(unknown, other), new OutcomeUnknownException("Writing failed.", other) })
        {
            var exchange = new Exchange();

            await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

            Assert.Equal(status, exchange.Status);
            Assert.NotEqual(OutcomeUnknownText, exchange.Message);
            Assert.DoesNotContain(exchange.Logs, record => record.Level == LogLevel.Error);
        }
    }

    [Fact]
    public async Task AnswersAViewThatDidNotCatchUpWith500AndAFixedTextOfItsOwnAndLogsTheFailureAsAnError()
    {
        var exchange = new Exchange();
        var exception = NotCaughtUpException.TimedOut(TimeSpan.FromMilliseconds(20));

        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(500, exchange.Status);
        Assert.Equal(NotCaughtUpText, exchange.Message);
        AssertFailureLogged(exchange, exception, 500);
    }

    public static TheoryData<Exception> InvitingToTryAgain => new()
    {
        new ConflictException(),
        new TransientException(),
        new OperationCanceledException(),
        new TimeoutException(),
        new PermanentException(),
    };

    [Theory]
    [MemberData(nameof(InvitingToTryAgain))]
    public async Task AnswersAViewThatDidNotCatchUpWithItsFixedTextAlsoIfItWrapsAStatusThatInvitesTryingAgain(Exception other)
    {
        var notCaughtUp = NotCaughtUpException.TimedOut(TimeSpan.FromMilliseconds(20));

        foreach (var exception in new Exception[] { new AggregateException(other, notCaughtUp), new AggregateException(notCaughtUp, other), NotCaughtUpException.ViewFailed(other) })
        {
            var exchange = new Exchange();

            await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

            Assert.Equal(500, exchange.Status);
            Assert.Equal(NotCaughtUpText, exchange.Message);
        }
    }

    // Of the two texts, the more careful one wins, since the write may not have succeeded.
    [Fact]
    public async Task AnswersAViewThatDidNotCatchUpAfterAWriteWhoseOutcomeIsUnknownWithTheTextOfTheUnknownOutcome()
    {
        var notCaughtUp = NotCaughtUpException.TimedOut(TimeSpan.FromMilliseconds(20));
        var unknown = new OutcomeUnknownException();

        foreach (var exception in new Exception[] { new AggregateException(notCaughtUp, unknown), new AggregateException(unknown, notCaughtUp), NotCaughtUpException.ViewFailed(unknown) })
        {
            var exchange = new Exchange();

            await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

            Assert.Equal(500, exchange.Status);
            Assert.Equal(OutcomeUnknownText, exchange.Message);
        }
    }

    [Theory]
    [MemberData(nameof(WithAStatusOfItsOwn))]
    public async Task AnswersAViewThatDidNotCatchUpThatHasAStatusOfItsOwnAsWellAsThatStatus(Exception other, int status)
    {
        var notCaughtUp = NotCaughtUpException.TimedOut(TimeSpan.FromMilliseconds(20));

        foreach (var exception in new Exception[] { new AggregateException(other, notCaughtUp), new AggregateException(notCaughtUp, other), NotCaughtUpException.ViewFailed(other) })
        {
            var exchange = new Exchange();

            await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

            Assert.Equal(status, exchange.Status);
            Assert.NotEqual(NotCaughtUpText, exchange.Message);
            Assert.DoesNotContain(exchange.Logs, record => record.Level == LogLevel.Error);
        }
    }

    // A permanent failure may name a secret, such as an API token that was rejected, which only
    // the log may hold.
    [Fact]
    public async Task Answers500WithAFixedTextAndLogsTheFailureAsAnError()
    {
        var exchange = new Exchange();
        var exception = new PermanentException("The API token 'secret' was rejected.");

        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(500, exchange.Status);
        Assert.Equal(InternalText, exchange.Message);
        Assert.DoesNotContain("secret", exchange.Body, StringComparison.Ordinal);
        AssertFailureLogged(exchange, exception, 500);
    }

    // An exception without a category is a bug, as a panic is in Go, so it is logged with its
    // stack, whatever it says.
    [Fact]
    public async Task AnswersAnExceptionWithoutACategoryWith500AndLogsItWithItsStack()
    {
        var exchange = new Exchange();
        var exception = Thrown(new InvalidOperationException("The shelf is on fire."));

        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(500, exchange.Status);
        Assert.Equal(InternalText, exchange.Message);
        AssertFailureLogged(exchange, exception, 500);
        Assert.NotNull(exchange.Logs.Single().Exception?.StackTrace);
    }

    [Fact]
    public async Task AnswersAValueThatIsNotARevisionWith500IfItIsAPermanentFailureAsWellAndLogsIt()
    {
        var exchange = new Exchange();
        var exception = new PermanentException("The view holds an ID that is not a revision.", new NotARevisionException("abc"));

        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(500, exchange.Status);
        AssertFailureLogged(exchange, exception, 500);
    }

    // The caller is gone, so the answer reaches nobody, and since nothing failed, it is not logged.
    [Fact]
    public async Task AnswersACallerWhoWentAwayWith499WithoutLoggingIt()
    {
        var exchange = new Exchange();
        exchange.HttpContext.RequestAborted = new CancellationToken(canceled: true);

        await HttpApi.RespondErrorAsync(exchange.HttpContext, new OperationCanceledException(exchange.HttpContext.RequestAborted));

        Assert.Equal(499, exchange.Status);
        Assert.Equal("The request was canceled.", exchange.Message);
        Assert.Empty(exchange.Logs);
    }

    // The caller is still there, so something else gave up on its behalf, such as a timeout of
    // the application, which is a failure of the server.
    [Fact]
    public async Task AnswersACancellationWhileTheCallerIsStillThereWith503AndLogsIt()
    {
        var exchange = new Exchange();
        var exception = new OperationCanceledException();

        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(503, exchange.Status);
        Assert.Equal(InternalText, exchange.Message);
        AssertFailureLogged(exchange, exception, 503);
    }

    [Fact]
    public async Task AnswersADeadlineThatRanOutWith503AndLogsIt()
    {
        var exchange = new Exchange();
        var exception = new TimeoutException("Reading timed out.");

        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(503, exchange.Status);
        Assert.Equal(InternalText, exchange.Message);
        AssertFailureLogged(exchange, exception, 503);
    }

    // Behind the timeouts of ASP.NET Core, the token of the request ends with the caller and with
    // the timeout, and only the timeout of the request tells them apart.
    [Fact]
    public async Task TellsACallerWhoWentAwayFromATimeoutOfTheRequest()
    {
        var wentAway = new Exchange();
        wentAway.HttpContext.Features.Set<IHttpRequestTimeoutFeature>(new RequestTimeout(hasRunOut: false));
        wentAway.HttpContext.RequestAborted = new CancellationToken(canceled: true);

        var timedOut = new Exchange();
        timedOut.HttpContext.Features.Set<IHttpRequestTimeoutFeature>(new RequestTimeout(hasRunOut: true));
        timedOut.HttpContext.RequestAborted = new CancellationToken(canceled: true);

        await HttpApi.RespondErrorAsync(wentAway.HttpContext, new OperationCanceledException());
        await HttpApi.RespondErrorAsync(timedOut.HttpContext, new OperationCanceledException());

        Assert.Equal(499, wentAway.Status);
        Assert.Empty(wentAway.Logs);
        Assert.Equal(503, timedOut.Status);
        Assert.Single(timedOut.Logs);
    }

    [Fact]
    public async Task AnswersATimeoutOfTheRequestWith503AndLogsIt()
    {
        await using var application = await TestApplication.StartAsync(
            application =>
            {
                application.UseRequestTimeouts();
                application.MapPost("/notes", async (HttpContext httpContext) =>
                {
                    try
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, httpContext.RequestAborted);
                    }
                    catch (OperationCanceledException exception)
                    {
                        await HttpApi.RespondErrorAsync(httpContext, exception);
                    }
                }).WithRequestTimeout(TimeSpan.FromMilliseconds(50));
            },
            services => services.AddRequestTimeouts());

        using var response = await SendAsync(application, "POST", "/notes");

        Assert.Equal(503, (int)response.StatusCode);
        Assert.Equal("{\"message\":\"An internal server error occurred.\"}\n", await BodyOf(response));
        Assert.Single(Logs(application), record => record.Level == LogLevel.Error);
    }

    // The answers of the kit keep their format, so that a caller sees one format for every
    // failure the kit answers, whatever ASP.NET Core does with the answers it writes itself.
    [Fact]
    public async Task KeepsItsFormatNextToTheProblemDetailsOfAspNetCore()
    {
        await using var application = await TestApplication.StartAsync(
            application =>
            {
                application.UseStatusCodePages();
                application.MapPost("/notes", (HttpContext httpContext) => HttpApi.RespondErrorAsync(httpContext, new ForbiddenException("Only librarians take notes.")));
            },
            services => services.AddProblemDetails());

        using var response = await SendAsync(application, "POST", "/notes");

        Assert.Equal(403, (int)response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("{\"message\":\"Only librarians take notes.\"}\n", await BodyOf(response));
    }

    // The function for the user, and turning a request into a command or a query, come before the
    // command or the query runs, so an unknown outcome or a view that did not catch up from there
    // is no outcome of the request, and answered as every other internal failure.
    [Fact]
    public async Task AnswersAFailureFromBeforeRunningAsAnInternalFailure()
    {
        foreach (var exception in new Exception[] { new OutcomeUnknownException(), NotCaughtUpException.TimedOut(TimeSpan.FromMilliseconds(20)) })
        {
            var exchange = new Exchange();

            await HttpApi.RespondErrorAsync(exchange.HttpContext, BeforeRunning.Mark(exception));

            Assert.Equal(500, exchange.Status);
            Assert.Equal(InternalText, exchange.Message);
            AssertFailureLogged(exchange, exception, 500);
        }
    }

    // A handler of the application may wrap what a building block threw, to add to it.
    [Fact]
    public async Task KeepsTheMarkOfAFailureFromBeforeRunningWhenItIsWrapped()
    {
        var exchange = new Exchange();
        var exception = new InvalidOperationException("Taking the note failed.", BeforeRunning.Mark(new OutcomeUnknownException()));

        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(InternalText, exchange.Message);
    }

    [Fact]
    public void KeepsTheTypeAndTheTextOfAFailureItMarks()
    {
        var exception = new OutcomeUnknownException("The outcome of writing to the subject '/notes/1' is unknown.");

        Assert.Same(exception, BeforeRunning.Mark(exception));
        Assert.Equal("The outcome of writing to the subject '/notes/1' is unknown.", exception.Message);
    }

    // The mark is kept apart from the data of the exception, as the command is, so that the kit adds
    // nothing there that error reporters and loggers write out.
    [Fact]
    public void LeavesTheDataOfAFailureItMarksEmpty()
    {
        foreach (var exception in new Exception[] { new OutcomeUnknownException(), NotCaughtUpException.TimedOut(TimeSpan.FromMilliseconds(20)) })
        {
            Assert.Empty(BeforeRunning.Mark(exception).Data);
        }
    }

    [Fact]
    public async Task LogsWithTheCategoryOfTheKitAndTheMethodAndTheRouteOfTheRequest()
    {
        var exchange = new Exchange("DELETE", "/notes/{id}");

        await HttpApi.RespondErrorAsync(exchange.HttpContext, new TransientException("The database is shutting down."));

        var record = Assert.Single(exchange.Logs);
        Assert.Equal("ArchitectureKit.AspNetCore.HttpApi", record.Category);
        Assert.Equal("DELETE", record.GetStructuredStateValue("Method"));
        Assert.Equal("/notes/{id}", record.GetStructuredStateValue("Route"));
        Assert.Equal("503", record.GetStructuredStateValue("Status"));
    }

    private static void AssertFailureLogged(Exchange exchange, Exception exception, int status)
    {
        var record = Assert.Single(exchange.Logs);
        Assert.Equal(LogLevel.Error, record.Level);
        Assert.Equal(100, record.Id.Id);
        Assert.Same(exception, record.Exception);
        Assert.Equal($"The request POST '/notes' failed and was answered with the status {status}.", record.Message);
    }

    private static Exception Thrown(Exception exception)
    {
        try
        {
            throw exception;
        }
        catch (Exception thrown)
        {
            return thrown;
        }
    }

    private sealed class RequestTimeout(bool hasRunOut) : IHttpRequestTimeoutFeature
    {
        public CancellationToken RequestTimeoutToken { get; } = new(canceled: hasRunOut);

        public void DisableTimeout()
        {
        }
    }
}
