using System;

namespace ArchitectureKit;

/// <summary>
/// Describes a projection run at one moment (see <see cref="ProjectionRun.Status"/>).
/// </summary>
/// <remarks>
/// Only the store creates one, so that it can grow without breaking those who read it.
/// </remarks>
public sealed record ProjectionStatus
{
    internal ProjectionStatus(Phase phase, DateTimeOffset since)
    {
        Phase = phase;
        Since = since;
    }

    /// <summary>
    /// Gets where the run stands.
    /// </summary>
    public Phase Phase { get; internal init; }

    /// <summary>
    /// Gets when the phase began. For <see cref="Phase.Reconnecting"/>, that is when the disruption
    /// began, not when the latest attempt did, so that it tells how long the projection has not
    /// been up to date.
    /// </summary>
    public DateTimeOffset Since { get; internal init; }

    /// <summary>
    /// Gets why the run is reconnecting or has stopped, such as a stream that broke off. It is
    /// <see langword="null"/> if the run was stopped by canceling its token, and in every other
    /// phase.
    /// </summary>
    public Exception? Error { get; internal init; }

    /// <summary>
    /// Gets how many times the run has tried to read again within the current disruption. It is 0
    /// outside of <see cref="Phase.Reconnecting"/>.
    /// </summary>
    public int Attempts { get; internal init; }

    /// <summary>
    /// Gets the ID of the last event the run has applied and committed, or <see langword="null"/>
    /// if there is none yet.
    /// </summary>
    public string? Revision { get; internal init; }

    /// <summary>
    /// Gets whether the run has caught up at least once. It stays <see langword="true"/> while the
    /// run reconnects later on, which tells a run that is behind for a while from one that has never
    /// been up to date.
    /// </summary>
    public bool HasCaughtUp { get; internal init; }
}
