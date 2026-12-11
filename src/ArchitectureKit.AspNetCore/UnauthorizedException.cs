using System;

namespace ArchitectureKit.AspNetCore;

/// <summary>
/// The caller of a request could not be determined, which <see cref="HttpApi.StatusFor"/> answers
/// with 401.
/// </summary>
/// <remarks>
/// It belongs to no category of the kit, since it is a status of HTTP rather than a failure of the
/// code, the data, or the configuration. A caller learns only that it is unauthorized, so its text
/// may give the details of why, for the log.
/// </remarks>
public class UnauthorizedException : Exception
{
    private const string DefaultMessage = "The request is unauthorized.";

    /// <summary>
    /// Creates the exception with the message <c>The request is unauthorized.</c>
    /// </summary>
    public UnauthorizedException()
        : base(DefaultMessage)
    {
    }

    /// <summary>
    /// Creates the exception with the given message.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    public UnauthorizedException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with the given message and the exception that caused it.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public UnauthorizedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
