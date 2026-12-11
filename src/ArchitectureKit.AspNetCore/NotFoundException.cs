using System;

namespace ArchitectureKit.AspNetCore;

/// <summary>
/// What a request asks for does not exist, which <see cref="HttpApi.StatusFor"/> answers with 404.
/// </summary>
/// <remarks>
/// It belongs to no category of the kit, since it is a status of HTTP rather than a failure of the
/// code, the data, or the configuration. Its text is handed on to the caller.
/// </remarks>
public class NotFoundException : Exception
{
    private const string DefaultMessage = "The requested resource was not found.";

    /// <summary>
    /// Creates the exception with the message <c>The requested resource was not found.</c>
    /// </summary>
    public NotFoundException()
        : base(DefaultMessage)
    {
    }

    /// <summary>
    /// Creates the exception with the given message.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    public NotFoundException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with the given message and the exception that caused it.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public NotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
