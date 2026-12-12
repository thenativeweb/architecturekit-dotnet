using System;

namespace ArchitectureKit;

/// <summary>
/// A projection failed, and the kit has something to add to the failure: the event at which it
/// failed, or the failure of the rollback that followed. The failure itself is the
/// <see cref="Exception.InnerException"/>, which keeps its category.
/// </summary>
/// <remarks>
/// <para>
/// A failure outside of applying an event, such as one of reading the checkpoint, of beginning a
/// transaction, or of committing one, has nothing to add, so it comes unchanged, or as the inner
/// exception of an <see cref="OperationCanceledException"/> once catching up is canceled.
/// </para>
/// <para>
/// It belongs to no category of its own, since it only wraps the failure, which tells whether
/// trying again may help.
/// </para>
/// </remarks>
public class ProjectionFailedException : Exception
{
    // Only the kit throws it, so that the event and the rollback failure it names are always the
    // ones of the failure it wraps.
    private ProjectionFailedException(string message, string? eventId, Exception cause, Exception? rollbackFailure)
        : base(message, cause)
    {
        EventId = eventId;
        RollbackFailure = rollbackFailure;
    }

    /// <summary>
    /// Gets the ID of the event at which the projection failed, or <see langword="null"/> if it
    /// failed outside of applying an event, such as when reading broke off.
    /// </summary>
    public string? EventId { get; }

    /// <summary>
    /// Gets the failure of the rollback that followed the failure, or <see langword="null"/> if
    /// there was nothing to roll back, or rolling back succeeded.
    /// </summary>
    public Exception? RollbackFailure { get; }

    // Names the event at which the projection failed, and the failure of the rollback that
    // followed, if any.
    internal static ProjectionFailedException AtEvent(string eventId, Exception cause, Exception? rollbackFailure) =>
        new(
            rollbackFailure is null
                ? $"Applying the event {Quoted.Of(eventId)} failed."
                : $"Applying the event {Quoted.Of(eventId)} failed, and rolling back failed as well.",
            eventId,
            cause,
            rollbackFailure);

    // Reports the failure of a rollback together with the failure outside of applying an event
    // that caused it, such as a stream that broke off.
    internal static ProjectionFailedException WithRollbackFailure(Exception cause, Exception rollbackFailure) =>
        new("The projection failed, and rolling back failed as well.", eventId: null, cause, rollbackFailure);
}
