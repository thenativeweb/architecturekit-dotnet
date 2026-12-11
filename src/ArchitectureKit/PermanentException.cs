using System;

namespace ArchitectureKit;

/// <summary>
/// Trying again will not help, since something is wrong with the code, the data, or the
/// configuration, for example an event whose data cannot be written as JSON, or a database that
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

    /// <summary>
    /// Creates the exception with the message <c>A permanent failure occurred.</c>
    /// </summary>
    public PermanentException()
        : base(DefaultMessage)
    {
    }

    /// <summary>
    /// Creates the exception with the given message.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    public PermanentException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with the given message and the exception that caused it.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public PermanentException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    // Marks a failure that the kit made around a failure of code that is not its own, such as the
    // constructor of an event, an upcaster, or the client, which the kit has sorted as permanent
    // itself, so that nothing the failure holds decides the status it is answered with, as Go
    // keeps such a failure as its text only. A failure that the application makes around another
    // is not marked, since the application may wrap a failure to keep the status of what it holds.
    // It is a mark rather than a type of its own, so that the kit throws the very type it names.
    internal bool HasForeignCause { get; init; }
}
