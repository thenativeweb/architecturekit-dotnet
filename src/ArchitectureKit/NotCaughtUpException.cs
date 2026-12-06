using System;

namespace ArchitectureKit;

/// <summary>
/// The exception that <see cref="RevisionedExtensions.WaitForWrittenAsync"/> throws when a view
/// did not catch up with written events, because the time ran out, the caller canceled waiting, or
/// the view could not be asked. The events were written, so the write has succeeded, and only the
/// view lags behind.
/// </summary>
/// <remarks>
/// <para>
/// It belongs to no category. It is not a <see cref="TransientException"/>, since trying the write
/// again would store its events twice, and not a <see cref="PermanentException"/>, since the view
/// may still catch up. So it is usually answered as the success that the write is, with the
/// revision of the events (see <see cref="Revision.Of"/>), for which the caller can wait itself.
/// </para>
/// <para>
/// If the caller canceled waiting, the inner exception is an <see cref="OperationCanceledException"/>
/// with the token of the caller, and if the view could not be asked, it is the exception of the
/// view, which keeps its category. Check for this exception before a category, which the inner
/// exception may belong to. If the time ran out, there is no inner exception.
/// </para>
/// </remarks>
public class NotCaughtUpException : Exception
{
    private NotCaughtUpException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }

    internal static NotCaughtUpException TimedOut(TimeSpan timeout) =>
        new($"The events were written, but the view did not catch up within {timeout}.", innerException: null);

    internal static NotCaughtUpException Canceled(OperationCanceledException cancellation) =>
        new("The events were written, but waiting for the view was canceled.", cancellation);

    internal static NotCaughtUpException ViewFailed(Exception failure) =>
        new($"The events were written, but the view could not be asked: {failure.Message}", failure);
}
