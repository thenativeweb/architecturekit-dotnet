using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace ArchitectureKit.AspNetCore;

/// <summary>
/// The building blocks of an HTTP API on top of ArchitectureKit, for the handlers of an
/// application.
/// </summary>
public static class HttpApi
{
    /// <summary>
    /// Gets the status code that the kit answers an exception with.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The first of these rows that matches wins:
    /// </para>
    /// <list type="table">
    /// <item><term>none</term><description>200</description></item>
    /// <item><term><see cref="UnauthorizedException"/></term><description>401</description></item>
    /// <item><term><see cref="ForbiddenException"/></term><description>403</description></item>
    /// <item><term><see cref="RequestTooLargeException"/></term><description>413</description></item>
    /// <item><term><see cref="UnsupportedMediaTypeException"/></term><description>415</description></item>
    /// <item><term><see cref="MalformedRequestException"/></term><description>400</description></item>
    /// <item><term><see cref="NotFoundException"/>, <see cref="NoItemsException"/></term><description>404</description></item>
    /// <item><term><see cref="DomainException"/></term><description>422</description></item>
    /// <item><term><see cref="OutcomeUnknownException"/></term><description>500</description></item>
    /// <item><term><see cref="NotCaughtUpException"/></term><description>500</description></item>
    /// <item><term><see cref="ConflictException"/></term><description>409</description></item>
    /// <item><term><see cref="TransientException"/></term><description>503</description></item>
    /// <item><term><see cref="TimeoutException"/></term><description>503</description></item>
    /// <item><term><see cref="OperationCanceledException"/></term><description>499</description></item>
    /// <item><term><see cref="PermanentException"/></term><description>500</description></item>
    /// <item><term><see cref="NotARevisionException"/>, <see cref="EmptyRangeException"/></term><description>400</description></item>
    /// <item><term>anything else</term><description>500</description></item>
    /// </list>
    /// </remarks>
    /// <param name="exception">The exception to answer, or <see langword="null"/> for none.</param>
    /// <returns>The status code.</returns>
    public static int StatusFor(Exception? exception)
    {
        if (exception is null)
        {
            return StatusCodes.Status200OK;
        }

        // Without a request, whether the caller went away cannot be told, so a cancellation counts
        // as one by its type alone.
        return StatusTable.Decide(exception, hasCallerGoneAway: true).Status;
    }

    /// <summary>
    /// Answers an exception in the format of the kit, as <c>{"message":"..."}</c>, with the status
    /// that <see cref="StatusFor"/> gives, and logs what the message leaves out.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A failure that the caller can fix, such as a <see cref="MalformedRequestException"/> or a
    /// <see cref="DomainException"/>, is answered with the text of the exception that decided the
    /// status, and is not logged. A refusal with 401 or 409, or a 404 for a
    /// <see cref="NoItemsException"/>, is answered with a fixed text, since its details may name
    /// internals, and logged as information. Every status of 500 and above is answered with a
    /// fixed text, and logged as an error: an unknown outcome and a view that did not catch up
    /// with texts of their own, which tell the caller not to simply try again.
    /// </para>
    /// <para>
    /// An <see cref="OperationCanceledException"/> is answered with 499, and not logged, only if
    /// the caller went away, that is, if <see cref="HttpContext.RequestAborted"/> ended, and not
    /// by a timeout of the request. Any other cancellation is a failure of the server, and is
    /// answered with 503.
    /// </para>
    /// </remarks>
    /// <param name="httpContext">The request to answer.</param>
    /// <param name="exception">The exception to answer.</param>
    /// <returns>A task that completes once the answer is written.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="httpContext"/> or <paramref name="exception"/> is <see langword="null"/>.
    /// </exception>
    public static Task RespondErrorAsync(HttpContext httpContext, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        return Failures.AnswerAsync(httpContext, exception);
    }
}
