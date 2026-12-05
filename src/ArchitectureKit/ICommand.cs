using System.Collections.Generic;

namespace ArchitectureKit;

/// <summary>
/// A command, which asks for something to be done to a subject, and declares under which
/// preconditions its events may be written.
/// </summary>
/// <remarks>
/// If a property of the command is named like one of these, implement the interface explicitly.
/// </remarks>
public interface ICommand
{
    /// <summary>
    /// Gets the subject the command acts on, whose state it is decided on, and to which its
    /// events are written.
    /// </summary>
    string Subject { get; }

    /// <summary>
    /// Gets the preconditions under which the events of the command may be written. Every
    /// command declares at least one, so that writing without any check is always a decision,
    /// never an oversight (see <see cref="Precondition.Unconditionally"/>).
    /// </summary>
    IReadOnlyList<Precondition> Preconditions { get; }
}
