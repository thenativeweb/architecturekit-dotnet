namespace ArchitectureKit;

/// <summary>
/// Where a projection run stands (see <see cref="ProjectionStatus"/>).
/// </summary>
public enum Phase
{
    /// <summary>
    /// The run applies the events that were already stored when it started, and has not caught up
    /// yet.
    /// </summary>
    CatchingUp,

    /// <summary>
    /// The run has caught up, and follows the events that are written.
    /// </summary>
    Live,

    /// <summary>
    /// Reading failed or the stream ended, and the run has not caught up again since. Waiting
    /// between attempts and catching up after them both belong to this phase.
    /// </summary>
    Reconnecting,

    /// <summary>
    /// The run has ended.
    /// </summary>
    Stopped,
}
