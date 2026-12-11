using System;

namespace ArchitectureKit.AspNetCore;

/// <summary>
/// The body of a request does not claim to be JSON, which <see cref="HttpApi.StatusFor"/>
/// answers with 415.
/// </summary>
/// <remarks>
/// It belongs to no category of the kit, since it is a status of HTTP rather than a failure of the
/// code, the data, or the configuration. Its text is handed on to the caller.
/// </remarks>
public class UnsupportedMediaTypeException : Exception
{
    private const string DefaultMessage = "The media type of the request is not supported.";

    /// <summary>
    /// Creates the exception with the message <c>The media type of the request is not supported.</c>
    /// </summary>
    public UnsupportedMediaTypeException()
        : base(DefaultMessage)
    {
    }

    /// <summary>
    /// Creates the exception with the given message.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    public UnsupportedMediaTypeException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with the given message and the exception that caused it.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public UnsupportedMediaTypeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
