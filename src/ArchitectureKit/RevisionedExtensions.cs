using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;

namespace ArchitectureKit;

/// <summary>
/// Waits for views that know how far their projection has come.
/// </summary>
public static class RevisionedExtensions
{
    /// <summary>
    /// Waits until the view has seen the events that a command wrote (see
    /// <see cref="Store.ExecuteAsync"/>), for a step on the server that builds on what was just
    /// written, such as one that reads from the view what the command has changed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It waits with <see cref="IRevisioned.WaitForAsync"/> for the revision of the events (see
    /// <see cref="Revision.Of"/>), for at most the given time, and completes once the view has
    /// reached it, and at once if no events were written, since there is nothing to wait for then.
    /// The step needs what was written, so running out of time is a failure.
    /// </para>
    /// <para>
    /// The write has succeeded in any case, and trying it again would store the events twice, so
    /// every failure is a <see cref="NotCaughtUpException"/>, which says why the view has not
    /// caught up. A handler that waits after a command usually answers it with success all the
    /// same, and with the revision of the events, for which the caller can wait itself.
    /// </para>
    /// </remarks>
    /// <param name="view">The view.</param>
    /// <param name="written">The events that the command wrote.</param>
    /// <param name="timeout">The longest time to wait, which has to be positive, since a view that has to catch up with a write that has just happened takes some time, and waiting no time at all would fail almost always.</param>
    /// <param name="cancellationToken">The token to stop waiting with.</param>
    /// <returns>A task that completes once the view has seen the events.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> or <paramref name="written"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not positive, or longer than .NET waits for, which is 2^32-2 milliseconds.</exception>
    /// <exception cref="NotCaughtUpException">The view did not catch up within the time, the token was canceled first, or the view could not be asked.</exception>
    public static Task WaitForWrittenAsync(this IRevisioned view, IEnumerable<Event> written, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        // A mistake fails at once, before the events are looked at, rather than only once some
        // events were written.
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(written);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(timeout, Waiting.Longest);

        var revision = Revision.Of(written);
        if (revision is null)
        {
            return Task.CompletedTask;
        }

        return WaitForAsync(view, revision, timeout, cancellationToken);
    }

    private static async Task WaitForAsync(IRevisioned view, string revision, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        waiting.CancelAfter(timeout);

        try
        {
            await view.WaitForAsync(revision, waiting.Token).ConfigureAwait(false);
        }

        // The cancellation of the caller is the cause, whatever the view made of it, such as a view
        // in a database that reports it in words of its own.
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            throw NotCaughtUpException.Canceled(new OperationCanceledException(cancellationToken));
        }

        // Only a cancellation once the time has run out is the timeout, since a view in a database
        // may time out on its own, which is a failure of the view.
        catch (OperationCanceledException) when (waiting.IsCancellationRequested)
        {
            throw NotCaughtUpException.TimedOut(timeout);
        }
        catch (Exception exception)
        {
            throw NotCaughtUpException.ViewFailed(exception);
        }
    }
}
