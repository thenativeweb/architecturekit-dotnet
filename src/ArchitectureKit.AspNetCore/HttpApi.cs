using System;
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
}
