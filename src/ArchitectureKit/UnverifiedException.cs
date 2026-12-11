using System;

namespace ArchitectureKit;

/// <summary>
/// An event that was read failed its verification: its hash does not match its content, or its
/// signature is missing or does not match the verification key.
/// </summary>
/// <remarks>
/// It is permanent, because reading the same event again yields the same result. It may point to a
/// security incident rather than a mistake, though, which is why it can be told apart from the
/// other permanent failures.
/// </remarks>
public class UnverifiedException : PermanentException
{
    private const string DefaultMessage = "An event could not be verified.";

    /// <summary>
    /// Creates the exception with the message <c>An event could not be verified.</c>
    /// </summary>
    public UnverifiedException()
        : base(DefaultMessage)
    {
    }

    /// <summary>
    /// Creates the exception with the given message.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    public UnverifiedException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with the given message and the exception that caused it.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public UnverifiedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
