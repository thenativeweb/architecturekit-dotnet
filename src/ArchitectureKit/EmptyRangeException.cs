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

    public EmptyRangeException()
        : base(DefaultMessage)
    {
    }

    public EmptyRangeException(string message)
        : base(message)
    {
    }

    public EmptyRangeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
