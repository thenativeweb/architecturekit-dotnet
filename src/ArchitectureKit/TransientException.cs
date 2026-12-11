using System;

namespace ArchitectureKit;

/// <summary>
/// The same attempt may succeed later, unchanged. A write that failed with it has certainly stored
/// nothing, so trying it again cannot store its events twice.
/// </summary>
/// <remarks>
/// A failure of the database keeps the exception of the client as its inner exception, so that
/// the status, the code, and the description the database gave stay reachable. It is the category,
/// though, that tells what the failure means.
/// </remarks>
public class TransientException : Exception
{
    private const string DefaultMessage = "A transient failure occurred.";

    /// <summary>
    /// Creates the exception with the message <c>A transient failure occurred.</c>
    /// </summary>
    public TransientException()
        : base(DefaultMessage)
    {
    }

    /// <summary>
    /// Creates the exception with the given message.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    public TransientException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with the given message and the exception that caused it.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public TransientException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
