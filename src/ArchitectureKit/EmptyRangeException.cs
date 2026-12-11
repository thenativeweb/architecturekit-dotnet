using System;

namespace ArchitectureKit;

/// <summary>
/// The bounds of a read leave no room for an event, such as a read from event 2 up to event 1 (see
/// <see cref="ReadOptions.Check"/>).
/// </summary>
/// <remarks>
/// It belongs to no category, since the bounds usually come from the caller, who has to correct
/// them, rather than from the code, the data, or the configuration. A range that is empty only for
/// now, since it lies after the last event written so far, is no empty range: a read of it hands
/// out no event, without failing.
/// </remarks>
public class EmptyRangeException : Exception
{
    private const string DefaultMessage = "The range is empty, since no event can lie in it.";

    /// <summary>
    /// Creates the exception with the message <c>The range is empty, since no event can lie in it.</c>
    /// </summary>
    public EmptyRangeException()
        : base(DefaultMessage)
    {
    }

    /// <summary>
    /// Creates the exception with the given message.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    public EmptyRangeException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with the given message and the exception that caused it.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public EmptyRangeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
