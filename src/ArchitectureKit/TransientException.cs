using System;

namespace ArchitectureKit;

/// <summary>
/// The same attempt may succeed later, unchanged. A write that failed with it has certainly stored
/// nothing, so trying it again can not store its events twice.
/// </summary>
/// <remarks>
/// A failure of the database keeps the exception of the client as its inner exception, so that
/// the status, the code, and the description the database gave stay reachable. It is the category,
/// though, that tells what the failure means.
/// </remarks>
public class TransientException : Exception
{
    private const string DefaultMessage = "A transient failure occurred.";

    public TransientException()
        : base(DefaultMessage)
    {
    }

    public TransientException(string message)
        : base(message)
    {
    }

    public TransientException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
