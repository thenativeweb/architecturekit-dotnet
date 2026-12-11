using System;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;

namespace ArchitectureKit;

/// <summary>
/// Creates projections.
/// </summary>
public static class Projection
{
    /// <summary>
    /// Creates a projection from a function, which applies every event, as it is stored. The
    /// projection keeps no checkpoint, so it is rebuilt from the first event every time it starts.
    /// </summary>
    /// <param name="apply">The function that applies an event.</param>
    /// <returns>The projection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="apply"/> is null.</exception>
    public static IProjection From(Func<Event, CancellationToken, Task> apply)
    {
        ArgumentNullException.ThrowIfNull(apply);

        return new FunctionProjection(apply);
    }

    /// <summary>
    /// Wraps a projection so that the given views record every event that reaches it, once the
    /// projection has applied it. Hand over every view the projection writes to, so that each of
    /// them can tell a reader how far it has come (see <see cref="IRevisioned"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The views record an event even when the projection ignores it, and that is the point: a
    /// projection skips what does not concern it, but a reader may be waiting for exactly the ID of
    /// that event. A view whose revision only counted the events it applied would leave such a
    /// reader waiting forever. An event that the projection fails to apply is not recorded.
    /// </para>
    /// <para>
    /// Use it with a view that keeps no transaction. Where data and revision have to become
    /// durable together, the revision belongs inside the transaction, and the projection has to
    /// write it itself. That is why a projection that is transactional as well cannot be tracked.
    /// </para>
    /// </remarks>
    /// <param name="projection">The projection.</param>
    /// <param name="views">The views that record the events.</param>
    /// <returns>The tracked projection, which is rebuilt from the first event every time it starts, as the given one is.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="projection"/> or <paramref name="views"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="projection"/> is transactional as well, or <paramref name="views"/> are empty or hold a view that is null.</exception>
    public static IProjection Tracking(IProjection projection, params IRevisionSink[] views)
    {
        var sinks = TrackableViews(projection, views);

        return new TrackedProjection(projection, sinks);
    }

    /// <summary>
    /// Wraps a resumable projection so that the given views record every event that reaches it, as
    /// <see cref="Tracking(IProjection, IRevisionSink[])"/> does. The tracked projection stays
    /// resumable: it reads and saves the checkpoint of the given one, and keeps its batch size.
    /// </summary>
    /// <param name="projection">The projection.</param>
    /// <param name="views">The views that record the events.</param>
    /// <returns>The tracked projection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="projection"/> or <paramref name="views"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="projection"/> is transactional as well, or <paramref name="views"/> are empty or hold a view that is null.</exception>
    public static IResumableProjection Tracking(IResumableProjection projection, params IRevisionSink[] views)
    {
        var sinks = TrackableViews(projection, views);

        return new TrackedResumableProjection(projection, sinks);
    }

    // Checks the arguments of Tracking, and copies the views, so that a caller who changes the
    // array later does not change what the projection records the events in. A mistake fails here,
    // rather than once the first event reaches the projection.
    private static IRevisionSink[] TrackableViews(IProjection projection, IRevisionSink[] views)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(views);

        RefuseTransactional(projection, "tracking it", "let it record the revision within its transactions instead");

        if (views.Length == 0)
        {
            throw new ArgumentException("Tracking needs at least one view to record the events in.", nameof(views));
        }

        for (var index = 0; index < views.Length; index++)
        {
            if (views[index] is null)
            {
                throw new ArgumentException($"The view at index {index} is null.", nameof(views));
            }
        }

        return [.. views];
    }

    // Refuses a projection that is transactional as well wherever it would be driven like one of
    // another kind, which would apply its events outside of its transactions, so that its data and
    // its checkpoint could drift apart. The way a projection is driven follows from the method it is
    // handed to, but one class can be of several kinds, so the compiler cannot tell this apart. The
    // parameter is named projection wherever this is called, which is why the exception names it.
    internal static void RefuseTransactional(IProjection projection, string driving, string instead) =>
        RefuseTransactional(projection.GetType(), driving, instead);

    // Refuses the type of a projection as the instance of it is refused, with the same exception,
    // for a projection that is checked before it is created.
    internal static void RefuseTransactional(Type projection, string driving, string instead)
    {
        if (typeof(ITransactionalProjection).IsAssignableFrom(projection))
        {
            throw new ArgumentException(TransactionalAsWell(driving, instead), nameof(projection));
        }
    }

    // Says why a projection that is transactional as well is refused, for the testing package as
    // well, which fails a test with it rather than throwing an ArgumentException.
    internal static string TransactionalAsWell(string driving, string instead) =>
        $"The projection is transactional as well, and {driving} would apply its events outside of its transactions, so {instead}.";

    private sealed class FunctionProjection(Func<Event, CancellationToken, Task> apply) : IProjection
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => apply(@event, cancellationToken);
    }

    private sealed class TrackedProjection(IProjection projection, IRevisionSink[] views) : IProjection
    {
        public async Task ApplyAsync(Event @event, CancellationToken cancellationToken)
        {
            await projection.ApplyAsync(@event, cancellationToken).ConfigureAwait(false);

            foreach (var view in views)
            {
                view.Seen(@event.Id);
            }
        }
    }

    // Wraps rather than derives from the tracked projection, so that the resumable projection is
    // held in one place only.
    private sealed class TrackedResumableProjection(IResumableProjection projection, IRevisionSink[] views) : IResumableProjection
    {
        private readonly TrackedProjection _tracked = new(projection, views);

        public int CatchUpBatchSize => projection.CatchUpBatchSize;

        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => _tracked.ApplyAsync(@event, cancellationToken);

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => projection.GetCheckpointAsync(cancellationToken);

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken) => projection.SaveCheckpointAsync(eventId, cancellationToken);
    }
}
