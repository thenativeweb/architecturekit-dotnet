using System;

namespace ArchitectureKit;

/// <summary>
/// Trying again will not help, since something is wrong with the code, the data, or the
/// configuration, for example an event whose data can not be written as JSON, or a database that
/// does not support what a request needs and has to be upgraded.
/// </summary>
/// <remarks>
/// A failure of the database keeps the exception of the client as its inner exception, so that
/// the status, the code, and the description the database gave stay reachable. It is the category,
/// though, that tells what the failure means.
/// </remarks>
public class PermanentException : Exception
{
    private const string DefaultMessage = "A permanent failure occurred.";

    public PermanentException()
        : base(DefaultMessage)
    {
    }

    public PermanentException(string message)
        : base(message)
    {
    }

    public PermanentException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
