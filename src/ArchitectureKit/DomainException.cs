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

    public DomainException()
        : base(DefaultMessage)
    {
    }

    public DomainException(string message)
        : base(message)
    {
    }

    public DomainException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
