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

    public MalformedRequestException()
        : base(DefaultMessage)
    {
    }

    public MalformedRequestException(string message)
        : base(message)
    {
    }

    public MalformedRequestException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
