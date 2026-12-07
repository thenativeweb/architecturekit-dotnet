using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArchitectureKit.AspNetCore;

// Answers a failure: with the status of the table, the message the caller is told, and a log entry
// for what the message leaves out, once.
internal static class Failures
{
    private const string OutcomeUnknownText = "The request may have succeeded, but its outcome is unknown.";

    private const string NotCaughtUpText = "The request succeeded, but its result is not visible yet.";

    private const string InternalText = "An internal server error occurred.";

    private const string UnauthorizedText = "The request is unauthorized.";

    private const string ConflictText = "The data has changed since it was read.";

    private const string CanceledText = "The request was canceled.";

    private const string NotFoundText = "The requested resource was not found.";

    public static Task AnswerAsync(HttpContext httpContext, Exception exception)
    {
        var (status, deciding) = StatusTable.Decide(exception, HasCallerGoneAway(httpContext));
        var message = Explain(httpContext, exception, status, deciding);

        return KitAnswer.WriteMessageAsync(httpContext, status, message);
    }

    // Answers a mistake of the application with 500, whatever the exceptions that it holds would
    // decide, since their statuses belong to what the application did, and not to the request.
    public static Task AnswerInternalAsync(HttpContext httpContext, Exception exception)
    {
        LogFailure(httpContext, exception, StatusCodes.Status500InternalServerError);

        return KitAnswer.WriteMessageAsync(httpContext, StatusCodes.Status500InternalServerError, InternalText);
    }

    public static void LogIncompleteAnswer(HttpContext httpContext, Exception exception)
    {
        HttpApiLog.AnsweredIncompletely(LoggerOf(httpContext), exception, httpContext.Request.Method, RouteOf(httpContext));
    }

    // Behind the timeouts of ASP.NET Core, the token of the request ends with the caller and with
    // the timeout, so only the token of the timeout tells them apart.
    private static bool HasCallerGoneAway(HttpContext httpContext)
    {
        if (!httpContext.RequestAborted.IsCancellationRequested)
        {
            return false;
        }

        var timeout = httpContext.Features.Get<IHttpRequestTimeoutFeature>();

        return timeout is null || !timeout.RequestTimeoutToken.IsCancellationRequested;
    }

    private static string Explain(HttpContext httpContext, Exception exception, int status, Exception deciding)
    {
        // A write whose outcome is unknown is an internal failure, and logged as one, but the
        // caller has to learn that the events may have been written, so that it does not simply
        // try again. Its exception may name internals, such as the subject, so it gets a fixed
        // text. That holds only if it decides the status: an exception that has a status of its
        // own as well, such as a ForbiddenException, keeps that status, and is explained as that
        // status is. It holds only once the command has begun, too: if it came from determining
        // the user, or from turning the request into a command or a query, the command or the
        // query has not run, so it is answered as any other internal failure below.
        if (deciding is OutcomeUnknownException && !BeforeRunning.IsMarked(exception))
        {
            LogFailure(httpContext, exception, status);

            return OutcomeUnknownText;
        }

        // A view that did not catch up with a write is an internal failure as well, and logged as
        // one, but the write has succeeded, which the caller has to learn, so that it does not try
        // again. As above, it gets a fixed text, only if it decides the status, and only if it did
        // not come before the command.
        if (deciding is NotCaughtUpException && !BeforeRunning.IsMarked(exception))
        {
            LogFailure(httpContext, exception, status);

            return NotCaughtUpText;
        }

        // Internal failures are not explained to the caller, but logged.
        if (status >= StatusCodes.Status500InternalServerError)
        {
            LogFailure(httpContext, exception, status);

            return InternalText;
        }

        // A refusal with 401 or 409 tells the caller what to do, sign in or read again, but its
        // exception may name internals, such as the key a token failed to verify with, or the
        // subject a precondition guarded. So it gets a fixed text, and since the server did not
        // fail, the exception is logged as information.
        if (status == StatusCodes.Status401Unauthorized)
        {
            LogRefusal(httpContext, exception, status);

            return UnauthorizedText;
        }

        if (status == StatusCodes.Status409Conflict)
        {
            LogRefusal(httpContext, exception, status);

            return ConflictText;
        }

        // The caller went away, so the request failed for no fault of the server. The exception
        // may name internals, such as the subject that was read, so it gets a fixed text, and
        // since nothing failed, it is not logged.
        if (status == StatusCodes.Status499ClientClosedRequest)
        {
            return CanceledText;
        }

        // A query that expects one item and finds none throws a NoItemsException, whose text does
        // not say what was not found, in the words of a package that knows nothing about HTTP. So
        // unless the application says itself what was not found, with a NotFoundException, the
        // caller is told what the status says, and the exception is logged as information, as
        // above.
        if (deciding is NoItemsException)
        {
            LogRefusal(httpContext, exception, status);

            return NotFoundText;
        }

        // Every other exception is written for the caller, such as the domain rule a command
        // broke, or what is wrong with a request.
        return deciding.Message;
    }

    private static void LogFailure(HttpContext httpContext, Exception exception, int status)
    {
        HttpApiLog.Failed(LoggerOf(httpContext), exception, httpContext.Request.Method, RouteOf(httpContext), status);
    }

    private static void LogRefusal(HttpContext httpContext, Exception exception, int status)
    {
        HttpApiLog.Refused(LoggerOf(httpContext), exception, httpContext.Request.Method, RouteOf(httpContext), status);
    }

    private static ILogger LoggerOf(HttpContext httpContext)
    {
        return httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(HttpApi));
    }

    private static string RouteOf(HttpContext httpContext)
    {
        return (httpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? string.Empty;
    }
}
