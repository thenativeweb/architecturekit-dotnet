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

    public NotFoundException()
        : base(DefaultMessage)
    {
    }

    public NotFoundException(string message)
        : base(message)
    {
    }

    public NotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
