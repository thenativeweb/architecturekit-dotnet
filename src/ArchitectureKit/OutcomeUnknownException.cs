using System;

namespace ArchitectureKit;

/// <summary>
/// A write failed in a way that leaves open whether its events were stored, for example because
/// the connection broke after the request had been sent, or because the answer was cut off.
/// </summary>
/// <remarks>
/// <para>
/// It belongs to no category. Trying the write again may store its events twice, and giving up
/// may lose events that were stored nonetheless, so neither is right in general. Find out what
/// happened by reading the subject, and decide then. The store never tries such a write again on
/// its own.
/// </para>
/// <para>
/// It keeps the exception of the client as its inner exception, which in turn keeps the failure
/// that left the outcome open.
/// </para>
/// </remarks>
public class OutcomeUnknownException : Exception
{
    private const string DefaultMessage = "The outcome of a write is unknown, since its events may have been stored.";

    public OutcomeUnknownException()
        : base(DefaultMessage)
    {
    }

    public OutcomeUnknownException(string message)
        : base(message)
    {
    }

    public OutcomeUnknownException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
