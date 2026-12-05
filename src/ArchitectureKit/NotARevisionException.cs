using System;

namespace ArchitectureKit;

/// <summary>
/// A value could not be read as a revision (see <see cref="ArchitectureKit.Revision.Parse"/>).
/// </summary>
/// <remarks>
/// It belongs to no category, since the value usually comes from the caller, who has to correct
/// it, rather than from the code, the data, or the configuration.
/// </remarks>
public class NotARevisionException : FormatException
{
    // Only the kit throws it, so that the revision it names is always the value that was refused.
    internal NotARevisionException(string revision)
        : base($"The value {Quoted.Of(revision)} is not a revision, since a revision is a decimal number from 0 to {ArchitectureKit.Revision.Largest}.")
    {
        Revision = revision;
    }

    /// <summary>
    /// Gets the value that is not a revision.
    /// </summary>
    public string Revision { get; }
}
