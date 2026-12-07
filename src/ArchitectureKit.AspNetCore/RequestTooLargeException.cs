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

    public RequestTooLargeException()
        : base(DefaultMessage)
    {
    }

    public RequestTooLargeException(string message)
        : base(message)
    {
    }

    public RequestTooLargeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
