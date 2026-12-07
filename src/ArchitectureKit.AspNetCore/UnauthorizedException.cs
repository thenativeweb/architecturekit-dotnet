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

    public UnauthorizedException()
        : base(DefaultMessage)
    {
    }

    public UnauthorizedException(string message)
        : base(message)
    {
    }

    public UnauthorizedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
