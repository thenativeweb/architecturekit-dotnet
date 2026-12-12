using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;

namespace ArchitectureKit.Testing;

/// <summary>
/// Drives a projection in a test, without a database, by handing it events, such as the ones that
/// <see cref="Stored.Events"/> creates.
/// </summary>
/// <remarks>
/// The events are handed over as they are, to <c>ApplyAsync</c>, so that the upcasters of a
/// <see cref="TypedProjection"/> run as they do when the store drives it. They are not verified,
/// and no checkpoint is saved. There is nothing to stop in a test, so the projection is handed a
/// token that is never canceled.
/// </remarks>
public static class ProjectionExtensions
{
    /// <summary>
    /// Hands the events to the projection, one after another.
    /// </summary>
    /// <param name="projection">The projection.</param>
    /// <param name="events">The events, as they are stored.</param>
    /// <returns>A task that completes once every event is applied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="projection"/> or <paramref name="events"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="events"/> holds an event that is null.</exception>
    /// <exception cref="ExpectationFailedException">The projection is transactional as well, so drive it with <see cref="ProjectTransactionalAsync"/>, or it failed to apply an event, which the exception names by its ID, with the failure as its inner exception.</exception>
    public static async Task ProjectAsync(this IProjection projection, params IEnumerable<Event> events)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(events);

        // The store refuses to drive such a projection like a plain one, so a test that did would
        // check what never runs.
        if (projection is ITransactionalProjection)
        {
            throw new ExpectationFailedException(Projection.TransactionalAsWell("driving it like this", "use ProjectTransactionalAsync instead"));
        }

        foreach (var @event in Checked(events))
        {
            try
            {
                await projection.ApplyAsync(@event, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                throw new ExpectationFailedException($"Applying the event {Quoted.Of(@event.Id)} failed: {exception.Message}", exception);
            }
        }
    }

    /// <summary>
    /// Hands the events to the projection within one transaction, as the store does for a batch,
    /// and commits it with the ID of the last event. Without events, no transaction is begun.
    /// </summary>
    /// <remarks>
    /// If the projection fails to apply an event, the transaction is rolled back. The transaction
    /// is disposed in any case.
    /// </remarks>
    /// <param name="projection">The projection.</param>
    /// <param name="events">The events, as they are stored.</param>
    /// <returns>A task that completes once the transaction is committed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="projection"/> or <paramref name="events"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="events"/> holds an event that is null.</exception>
    /// <exception cref="ExpectationFailedException">Beginning the transaction, applying an event, or committing the transaction failed, with the failure as its inner exception; a failure of applying an event names it by its ID, and a failure of rolling back, if any.</exception>
    public static async Task ProjectTransactionalAsync(this ITransactionalProjection projection, params IEnumerable<Event> events)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(events);

        var checkedEvents = Checked(events);
        if (checkedEvents.Length == 0)
        {
            return;
        }

        ITransaction transaction;
        try
        {
            transaction = await projection.BeginAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            throw new ExpectationFailedException($"Beginning a transaction failed: {exception.Message}", exception);
        }

        foreach (var @event in checkedEvents)
        {
            try
            {
                await transaction.ApplyAsync(@event, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                var rollbackFailure = await RollBackAsync(transaction).ConfigureAwait(false);

                // A failing rollback is reported alongside the failure that caused it, never
                // instead of it, which stays the inner exception.
                var message = rollbackFailure is null
                    ? $"Applying the event {Quoted.Of(@event.Id)} failed: {exception.Message}"
                    : $"Applying the event {Quoted.Of(@event.Id)} failed: {exception.Message} Rolling back failed as well: {rollbackFailure.Message}";

                throw new ExpectationFailedException(message, exception);
            }
        }

        // The transaction is disposed of here only once every event is applied, since rolling
        // back disposes of it otherwise. As in the store, a failure of disposing replaces one of
        // committing.
        await using (transaction.ConfigureAwait(false))
        {
            // A transaction whose commit failed may be committed after all, so it is not rolled
            // back, as the store does not roll it back either.
            try
            {
                await transaction.CommitAsync(checkedEvents[^1].Id, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                throw new ExpectationFailedException($"Committing the transaction failed: {exception.Message}", exception);
            }
        }
    }

    // Rolls the transaction back and disposes of it, and returns what either threw, if anything.
    // Disposing is part of rolling back, as it is in the store, so that a failure of disposing is
    // reported alongside the failure that caused the rollback, rather than replacing it.
    private static async Task<Exception?> RollBackAsync(ITransaction transaction)
    {
        try
        {
            await using (transaction.ConfigureAwait(false))
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }

            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    // The events are checked before the first one is applied, so that a test with a null event
    // fails before it changes anything.
    private static Event[] Checked(IEnumerable<Event> events)
    {
        var checkedEvents = events.ToArray();
        if (checkedEvents.Any(@event => @event is null))
        {
            throw new ArgumentException("The events hold an event that is null.", nameof(events));
        }

        return checkedEvents;
    }
}
