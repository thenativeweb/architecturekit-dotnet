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

    public UnverifiedException()
        : base(DefaultMessage)
    {
    }

    public UnverifiedException(string message)
        : base(message)
    {
    }

    public UnverifiedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
