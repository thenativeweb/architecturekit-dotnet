using System;

namespace ArchitectureKit.AspNetCore;

/// <summary>
/// The body of a request is larger than what is read, which <see cref="HttpApi.StatusFor"/>
/// answers with 413.
/// </summary>
/// <remarks>
/// It belongs to no category of the kit, since it is a status of HTTP rather than a failure of the
/// code, the data, or the configuration. Its text is handed on to the caller.
/// </remarks>
public class RequestTooLargeException : Exception
{
    private const string DefaultMessage = "The request body is too large.";

    /// <summary>
    /// Creates the exception with the message <c>The request body is too large.</c>
    /// </summary>
    public RequestTooLargeException()
        : base(DefaultMessage)
    {
    }

    /// <summary>
    /// Creates the exception with the given message.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    public RequestTooLargeException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with the given message and the exception that caused it.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public RequestTooLargeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
