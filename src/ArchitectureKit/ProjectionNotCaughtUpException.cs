using System;

namespace ArchitectureKit;

/// <summary>
/// The exception that <see cref="ProjectionRun.WaitCaughtUpAsync"/> throws when a projection run
/// ended before it caught up. If the run failed, the failure is the inner exception, which keeps
/// its category. If the run was stopped by canceling its token, there is no inner exception, and
/// the exception belongs to no category.
/// </summary>
/// <remarks>
/// Only the store creates one, as it creates the runs.
/// </remarks>
public class ProjectionNotCaughtUpException : Exception
{
    private ProjectionNotCaughtUpException(string message, string? projection, string subject, Exception? innerException)
        : base(message, innerException)
    {
        Projection = projection;
        Subject = subject;
    }

    /// <summary>
    /// Gets the name of the projection (see <see cref="ProjectionOptions.Name"/>), or
    /// <see langword="null"/> if it has none, which <see cref="Subject"/> tells it apart by then.
    /// </summary>
    public string? Projection { get; }

    /// <summary>
    /// Gets the subject the projection reads.
    /// </summary>
    public string Subject { get; }

    internal static ProjectionNotCaughtUpException Failed(ProjectionRun run, Exception failure) =>
        new($"{TitleOf(run)} failed before it caught up.", run.Name, run.Subject, failure);

    internal static ProjectionNotCaughtUpException Stopped(ProjectionRun run) =>
        new($"{TitleOf(run)} stopped before it caught up.", run.Name, run.Subject, innerException: null);

    // Names the projection by its name, or, without one, by the subject it reads, so that the
    // message tells which of several runs it is about either way.
    private static string TitleOf(ProjectionRun run) =>
        run.Name is null
            ? $"The projection of the subject {Quoted.Of(run.Subject)}"
            : $"The projection {Quoted.Of(run.Name)}";
}
