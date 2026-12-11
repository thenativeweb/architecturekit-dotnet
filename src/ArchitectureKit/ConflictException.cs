using System;

namespace ArchitectureKit;

/// <summary>
/// A precondition of the write did not hold. It is transient, because the state it disagreed with
/// has moved on.
/// </summary>
/// <remarks>
/// An event that does not match its schema is not a conflict, although EventSourcingDB refuses the
/// write for it as well. Writing it again yields the same result, so it is reported as a
/// <see cref="PermanentException"/>.
/// </remarks>
public class ConflictException : TransientException
{
    private const string DefaultMessage = "A precondition did not hold.";

    /// <summary>
    /// Creates the exception with the message <c>A precondition did not hold.</c>
    /// </summary>
    public ConflictException()
        : base(DefaultMessage)
    {
    }

    /// <summary>
    /// Creates the exception with the given message.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    public ConflictException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with the given message and the exception that caused it.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public ConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
