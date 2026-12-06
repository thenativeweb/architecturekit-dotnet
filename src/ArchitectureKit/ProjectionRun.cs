using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ArchitectureKit;

/// <summary>
/// A projection that runs in the background. It tells when the projection has caught up, when it
/// has ended, and where it stands.
/// </summary>
public sealed class ProjectionRun
{
    private readonly TimeProvider _timeProvider;

    // The tasks complete without running anything of those who wait for them on the task of the
    // run, so that a slow continuation does not hold the projection up.
    private readonly TaskCompletionSource _caughtUp = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Guards the status, which the run changes and anyone may read at any moment.
    private readonly Lock _lock = new();

    private ProjectionStatus _status;

    internal ProjectionRun(string? name, string subject, TimeProvider timeProvider)
    {
        Name = name;
        Subject = subject;
        _timeProvider = timeProvider;
        _status = new ProjectionStatus(Phase.CatchingUp, timeProvider.GetUtcNow());

        // A failure that ends a run before it has caught up fails both tasks, and Completion is
        // the one to observe it with, so the same failure on CaughtUp is marked as observed, rather
        // than reported as unobserved once nobody waits for it.
        _ = _caughtUp.Task.ContinueWith(
            task => _ = task.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>
    /// Gets the name of the projection (see <see cref="ProjectionOptions.Name"/>), or
    /// <see langword="null"/> if it has none.
    /// </summary>
    public string? Name { get; }

    /// <summary>
    /// Gets a task that completes once the run has applied the events that were stored when it
    /// started. It completes only once, and stays completed while the run reconnects later on.
    /// </summary>
    /// <remarks>
    /// If the run ends before it has caught up, the task ends as well: it fails with the failure the
    /// run ended with, or is canceled if the run was stopped by canceling its token. To wait for
    /// several runs, and to learn which of them did not catch up, see <see cref="WaitCaughtUpAsync"/>.
    /// </remarks>
    public Task CaughtUp => _caughtUp.Task;

    /// <summary>
    /// Gets a task that completes once the run has ended. It completes successfully if the run was
    /// stopped by canceling its token, which is how a projection is stopped, and fails with the
    /// failure the run ended with otherwise.
    /// </summary>
    public Task Completion => _completion.Task;

    /// <summary>
    /// Gets where the run stands at this moment.
    /// </summary>
    public ProjectionStatus Status
    {
        get
        {
            lock (_lock)
            {
                return _status;
            }
        }
    }

    // The subject the projection reads, which tells a run without a name apart.
    internal string Subject { get; }

    /// <summary>
    /// Waits until every one of the runs has caught up, such as before an application starts to
    /// answer queries. It waits for all of them at once, and fails as soon as one of them ends
    /// before it has caught up.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A run that has caught up counts as caught up, even if it has ended since. If more than one
    /// thing keeps the runs from catching up by the time it looks, a run that failed comes first,
    /// the first of them among the given runs, since its failure tells why. The token comes next,
    /// since a run that was stopped usually stopped because the same token was canceled, and a run
    /// that was stopped comes last.
    /// </para>
    /// <para>
    /// Without any run, it returns at once, since none of them is behind.
    /// </para>
    /// </remarks>
    /// <param name="runs">The runs to wait for.</param>
    /// <param name="cancellationToken">The token to stop waiting with.</param>
    /// <returns>A task that completes once every run has caught up.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="runs"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="runs"/> holds a run that is null.</exception>
    /// <exception cref="ProjectionNotCaughtUpException">A run ended before it caught up.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled before every run caught up.</exception>
    public static Task WaitCaughtUpAsync(IEnumerable<ProjectionRun> runs, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runs);

        var checkedRuns = runs.ToArray();
        if (checkedRuns.Any(run => run is null))
        {
            throw new ArgumentException("The runs hold a run that is null.", nameof(runs));
        }

        return WaitCaughtUpCoreAsync(checkedRuns, cancellationToken);
    }

    private static async Task WaitCaughtUpCoreAsync(ProjectionRun[] checkedRuns, CancellationToken cancellationToken)
    {
        var tokenCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(() => tokenCanceled.TrySetResult());

        // CaughtUp completes once a run has caught up, and once it has ended before, so whatever
        // decides the answer completes one of them, or cancels the token. The answer is then looked
        // at anew, from the status of every run, in a fixed order.
        //
        // The waiting is for the runs that had not caught up when their status was read, whether
        // their task has completed by now or not. A run may catch up right after its status was
        // read, and leaving out the tasks that have completed by the time of waiting would then
        // leave nothing to wait for but the token. A task that has completed already ends the
        // waiting at once instead, so that the answer is looked at anew, and a run that has caught
        // up is not waited for again, so this does not spin.
        var notCaughtUp = RunsNotCaughtUp(checkedRuns, cancellationToken);
        while (notCaughtUp.Count > 0)
        {
            await Task.WhenAny(notCaughtUp.Select(run => run.CaughtUp).Append(tokenCanceled.Task)).ConfigureAwait(false);

            notCaughtUp = RunsNotCaughtUp(checkedRuns, cancellationToken);
        }
    }

    // Returns the runs that have not caught up yet, which is none once every run has, and throws if
    // the answer is that they will not.
    private static List<ProjectionRun> RunsNotCaughtUp(ProjectionRun[] runs, CancellationToken cancellationToken)
    {
        var notCaughtUp = new List<ProjectionRun>();
        ProjectionRun? stopped = null;

        foreach (var run in runs)
        {
            // The status tells at one moment whether the run has caught up and whether it has
            // ended, which the tasks would only tell one after the other, while the run moves on.
            var status = run.Status;
            if (status.HasCaughtUp)
            {
                continue;
            }

            notCaughtUp.Add(run);
            if (status.Phase != Phase.Stopped)
            {
                continue;
            }

            if (status.Error is { } failure)
            {
                throw ProjectionNotCaughtUpException.Failed(run, failure);
            }

            stopped ??= run;
        }

        if (notCaughtUp.Count == 0)
        {
            return notCaughtUp;
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (stopped is not null)
        {
            throw ProjectionNotCaughtUpException.Stopped(stopped);
        }

        return notCaughtUp;
    }

    // Records that the run has caught up, at first or after a disruption.
    internal void CaughtUpNow()
    {
        lock (_lock)
        {
            _status = _status with
            {
                Phase = Phase.Live,
                Since = _timeProvider.GetUtcNow(),
                Error = null,
                Attempts = 0,
                HasCaughtUp = true,
            };
        }

        _caughtUp.TrySetResult();
    }

    // Records that reading failed or the stream ended, and that the run is about to try again.
    internal void Disrupted(Exception error)
    {
        lock (_lock)
        {
            var isNew = _status.Phase != Phase.Reconnecting;

            _status = _status with
            {
                Phase = Phase.Reconnecting,
                Since = isNew ? _timeProvider.GetUtcNow() : _status.Since,
                Error = error,
                Attempts = isNew ? 1 : _status.Attempts + 1,
            };
        }
    }

    // Records the last event that has been applied and committed.
    internal void Committed(string eventId)
    {
        lock (_lock)
        {
            _status = _status with { Revision = eventId };
        }
    }

    // Records that the run has ended, with the failure it ended with, or without one if it was
    // stopped by canceling the given token.
    internal void Stop(Exception? error, CancellationToken cancellationToken)
    {
        // The status is changed before the tasks complete, so that whoever waits for them sees the
        // status they complete with.
        lock (_lock)
        {
            _status = _status with
            {
                Phase = Phase.Stopped,
                Since = _timeProvider.GetUtcNow(),
                Error = error,
                Attempts = 0,
            };
        }

        if (error is null)
        {
            _caughtUp.TrySetCanceled(cancellationToken);
            _completion.TrySetResult();

            return;
        }

        _caughtUp.TrySetException(error);
        _completion.TrySetException(error);
    }
}
