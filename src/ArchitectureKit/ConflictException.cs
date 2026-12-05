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

    public ConflictException()
        : base(DefaultMessage)
    {
    }

    public ConflictException(string message)
        : base(message)
    {
    }

    public ConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
