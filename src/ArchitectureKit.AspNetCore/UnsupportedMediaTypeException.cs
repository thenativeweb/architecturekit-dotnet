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

    public UnsupportedMediaTypeException()
        : base(DefaultMessage)
    {
    }

    public UnsupportedMediaTypeException(string message)
        : base(message)
    {
    }

    public UnsupportedMediaTypeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
