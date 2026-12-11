using System;

namespace ArchitectureKit.AspNetCore;

/// <summary>
/// A request could not be read, or could not be turned into a command or a query, which
/// <see cref="HttpApi.StatusFor"/> answers with 400.
/// </summary>
/// <remarks>
/// It belongs to no category of the kit, since it is a status of HTTP rather than a failure of the
/// code, the data, or the configuration. Its text is handed on to the caller, who has to correct
/// the request.
/// </remarks>
public class MalformedRequestException : Exception
{
    private const string DefaultMessage = "The request is malformed.";

    /// <summary>
    /// Creates the exception with the message <c>The request is malformed.</c>
    /// </summary>
    public MalformedRequestException()
        : base(DefaultMessage)
    {
    }

    /// <summary>
    /// Creates the exception with the given message.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    public MalformedRequestException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with the given message and the exception that caused it.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public MalformedRequestException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
