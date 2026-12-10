using System.Collections;
using System.Collections.Generic;
using System.Threading;

namespace ArchitectureKit.DependencyInjection;

/// <summary>
/// The runs of the projections that are registered with the container (see
/// <see cref="ServiceCollectionExtensions.AddProjection{TProjection}"/>), in the order they were
/// registered. It is empty until the application starts them.
/// </summary>
/// <remarks>
/// To wait until the projections have caught up, hand the runs to
/// <see cref="ProjectionRun.WaitCaughtUpAsync"/> once the application has started, since it
/// completes at once while they are empty.
/// </remarks>
public sealed class ProjectionRuns : IReadOnlyList<ProjectionRun>
{
    // The runs are replaced as a whole, once the application starts them, so that anyone who reads
    // them at the same moment sees either none or all of them, without a lock.
    private ProjectionRun[] _runs = [];

    internal ProjectionRuns()
    {
    }

    /// <summary>
    /// Gets the number of runs.
    /// </summary>
    public int Count => Volatile.Read(ref _runs).Length;

    /// <summary>
    /// Gets the run at the given position.
    /// </summary>
    /// <param name="index">The position of the run, counted from zero.</param>
    /// <returns>The run.</returns>
    public ProjectionRun this[int index] => Volatile.Read(ref _runs)[index];

    /// <summary>
    /// Returns an enumerator that goes through the runs.
    /// </summary>
    /// <returns>The enumerator.</returns>
    public IEnumerator<ProjectionRun> GetEnumerator() => ((IEnumerable<ProjectionRun>)Volatile.Read(ref _runs)).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal void Replace(ProjectionRun[] runs) => Volatile.Write(ref _runs, runs);
}
