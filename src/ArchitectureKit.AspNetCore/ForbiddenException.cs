using System;

namespace ArchitectureKit.AspNetCore;

/// <summary>
/// The caller of a request is known, but not allowed to do what it asks for, which
/// <see cref="HttpApi.StatusFor"/> answers with 403.
/// </summary>
/// <remarks>
/// It belongs to no category of the kit, since it is a status of HTTP rather than a failure of the
/// code, the data, or the configuration. Its text is handed on to the caller.
/// </remarks>
public class ForbiddenException : Exception
{
    private const string DefaultMessage = "The request is forbidden.";

    /// <summary>
    /// Creates the exception with the message <c>The request is forbidden.</c>
    /// </summary>
    public ForbiddenException()
        : base(DefaultMessage)
    {
    }

    /// <summary>
    /// Creates the exception with the given message.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    public ForbiddenException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with the given message and the exception that caused it.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public ForbiddenException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
