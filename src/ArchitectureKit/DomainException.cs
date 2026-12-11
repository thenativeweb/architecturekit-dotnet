using System;

namespace ArchitectureKit;

/// <summary>
/// A business rule rejected what was asked for. This is not a failure in the technical sense, but
/// a valid answer: the caller has to change what it asks for, since asking again will not help.
/// </summary>
/// <remarks>
/// The message reaches the caller exactly as it is given, so it is written for them. Derive from
/// this exception to sort an exception of the application under this category.
/// </remarks>
public class DomainException : Exception
{
    private const string DefaultMessage = "A domain rule was violated.";

    /// <summary>
    /// Creates the exception with the message <c>A domain rule was violated.</c>
    /// </summary>
    public DomainException()
        : base(DefaultMessage)
    {
    }

    /// <summary>
    /// Creates the exception with the given message.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    public DomainException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with the given message and the exception that caused it.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public DomainException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
