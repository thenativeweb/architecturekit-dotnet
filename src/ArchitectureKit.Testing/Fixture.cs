using System;
using System.Collections.Generic;
using EventSourcingDb.Types;

namespace ArchitectureKit.Testing;

/// <summary>
/// Given-when-then for deciders, without a database: a decider is a function of a command and a
/// state, so a test gives it the history the state is built from, lets it decide on a command, and
/// checks the decision.
/// </summary>
/// <example>
/// <code>
/// using static ArchitectureKit.Testing.Fixture;
///
/// var decision = await Given(borrowBook, new BookAcquired("2001")).WhenAsync(new BorrowBook("42", "jane"));
///
/// decision
///     .ThenEvents(new BookBorrowed("jane"))
///     .ThenPreconditions(Precondition.OnStateRead());
/// </code>
/// </example>
public static class Fixture
{
    /// <summary>
    /// Builds the state of the decider from the given events, which is how a test usually spells
    /// out a history.
    /// </summary>
    /// <typeparam name="TCommand">The type of the commands the decider decides on.</typeparam>
    /// <typeparam name="TState">The type of the state the decider decides on.</typeparam>
    /// <param name="decider">The decider to test.</param>
    /// <param name="history">The events to build the state from, in order.</param>
    /// <returns>The fixture, to let the decider decide on a command.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="decider"/> or <paramref name="history"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="history"/> holds an event that is null.</exception>
    /// <exception cref="ExpectationFailedException">The state cannot be built from <paramref name="history"/>, for example since it has no rule for one of the events.</exception>
    public static Fixture<TCommand, TState> Given<TCommand, TState>(Decider<TCommand, TState> decider, params IEnumerable<IEvent> history)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(decider);
        ArgumentNullException.ThrowIfNull(history);

        return new Fixture<TCommand, TState>(decider, Built(nameof(Given), () => decider.State.Replay(history)));
    }

    /// <summary>
    /// Builds the state of the decider from the given events as the database stores them, which
    /// runs the upcasters of the state on the way. Use it to test that an event of an older type
    /// still arrives correctly, which typed events cannot show (see <see cref="Stored"/>).
    /// </summary>
    /// <typeparam name="TCommand">The type of the commands the decider decides on.</typeparam>
    /// <typeparam name="TState">The type of the state the decider decides on.</typeparam>
    /// <param name="decider">The decider to test.</param>
    /// <param name="history">The events to build the state from, as the database stores them, in order.</param>
    /// <returns>The fixture, to let the decider decide on a command.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="decider"/> or <paramref name="history"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="history"/> holds an event that is null.</exception>
    /// <exception cref="ExpectationFailedException">The state cannot be built from <paramref name="history"/>, for example since it has no rule for one of the events.</exception>
    public static Fixture<TCommand, TState> GivenStored<TCommand, TState>(Decider<TCommand, TState> decider, params IEnumerable<Event> history)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(decider);
        ArgumentNullException.ThrowIfNull(history);

        return new Fixture<TCommand, TState>(decider, Built(nameof(GivenStored), () => decider.State.ReplayStored(history)));
    }

    // Builds the state, and fails the test if the kit refuses to, for example for an event the
    // state has no rule for. Other exceptions are mistakes in the test or in the rules of the state,
    // which the test sees as they are, as it would see them from the store.
    private static TState Built<TState>(string given, Func<TState> build)
    {
        try
        {
            return build();
        }
        catch (PermanentException exception)
        {
            throw new ExpectationFailedException($"{given} cannot build the state from the history: {exception.Message}", exception);
        }
    }
}
