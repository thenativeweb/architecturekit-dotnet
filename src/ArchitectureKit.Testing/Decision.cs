using System;
using System.Collections.Generic;
using System.Linq;

namespace ArchitectureKit.Testing;

/// <summary>
/// The decision of a decider on a command: events, nothing, or an exception. Every assertion
/// returns the decision again, so that assertions can be chained, and throws an
/// <see cref="ExpectationFailedException"/> if its expectation does not hold.
/// </summary>
/// <typeparam name="TCommand">The type of the commands the decider decides on.</typeparam>
/// <typeparam name="TState">The type of the state the decider decides on.</typeparam>
public sealed class Decision<TCommand, TState>
    where TCommand : ICommand
{
    private readonly TCommand _command;

    private readonly TState _state;

    // The data of every event as JSON, as the store would write it, which is what ThenEvents
    // compares.
    private readonly IReadOnlyList<EncodedEvent> _encoded;

    private Decision(TCommand command, TState state, IReadOnlyList<IEvent> events, IReadOnlyList<EncodedEvent> encoded, Exception? exception)
    {
        _command = command;
        _state = state;
        _encoded = encoded;
        Events = events;
        Exception = exception;
    }

    /// <summary>
    /// Gets the events the decider decided on, which the store would write. It is empty if the
    /// command failed.
    /// </summary>
    public IReadOnlyList<IEvent> Events { get; }

    /// <summary>
    /// Gets the exception the command failed with, or <see langword="null"/> if it did not fail.
    /// </summary>
    public Exception? Exception { get; }

    /// <summary>
    /// Expects exactly the given events, in this order. Two events are the same if they have the
    /// same event type and their data is written as the same JSON, as the store writes it.
    /// </summary>
    /// <param name="expected">The events to expect.</param>
    /// <returns>The decision, to chain further assertions.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="expected"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="expected"/> holds an event that is null.</exception>
    /// <exception cref="ExpectationFailedException">The command failed, or the decider decided on other events.</exception>
    public Decision<TCommand, TState> ThenEvents(params IEnumerable<IEvent> expected)
    {
        ArgumentNullException.ThrowIfNull(expected);

        var expectedEvents = expected.ToArray();
        if (expectedEvents.Any(@event => @event is null))
        {
            throw new ArgumentException("The expected events hold an event that is null.", nameof(expected));
        }

        FailIfFailed("Expected events");

        if (Events.Count != expectedEvents.Length)
        {
            throw new ExpectationFailedException($"Expected {Counted.Of(expectedEvents.Length, "event")}, got {Described(Events)}.");
        }

        for (var index = 0; index < expectedEvents.Length; index++)
        {
            var actual = _encoded[index];
            var expectedType = EventTypes.Of(expectedEvents[index]);

            if (actual.Type != expectedType)
            {
                throw new ExpectationFailedException(
                    $"The event at index {index} has the type {Quoted.Of(actual.Type)}, but the type {Quoted.Of(expectedType)} was expected.");
            }

            string expectedData;
            try
            {
                expectedData = DecidedEvents.DataOf(expectedEvents[index]).GetRawText();
            }
            catch (Exception exception)
            {
                throw new ExpectationFailedException($"The expected event at index {index} cannot be written as JSON: {exception.Message}", exception);
            }

            var actualData = actual.Data.GetRawText();
            if (actualData != expectedData)
            {
                throw new ExpectationFailedException($"The event at index {index} has the data {actualData}, but {expectedData} was expected.");
            }
        }

        return this;
    }

    /// <summary>
    /// Expects neither events nor an exception, which is what a command does when there is nothing
    /// left to do.
    /// </summary>
    /// <returns>The decision, to chain further assertions.</returns>
    /// <exception cref="ExpectationFailedException">The command failed, or the decider decided on events.</exception>
    public Decision<TCommand, TState> ThenNothing()
    {
        FailIfFailed("Expected nothing to happen");

        if (Events.Count > 0)
        {
            throw new ExpectationFailedException($"Expected nothing to happen, got {Described(Events)}.");
        }

        return this;
    }

    /// <summary>
    /// Expects the command to have failed with an exception of the given type, or of a type derived
    /// from it, which covers a category, such as <see cref="PermanentException"/>, as well as an
    /// exception of the domain. The given function tells apart exceptions of the same type, for
    /// example by their message.
    /// </summary>
    /// <typeparam name="TException">The type of the exception to expect.</typeparam>
    /// <param name="matches">A function that tells whether the exception is the one to expect, or <see langword="null"/> to expect any exception of the type.</param>
    /// <returns>The decision, to chain further assertions.</returns>
    /// <exception cref="ExpectationFailedException">The command did not fail, failed with an exception of another type, or with one that <paramref name="matches"/> does not accept.</exception>
    public Decision<TCommand, TState> ThenFailed<TException>(Func<TException, bool>? matches = null)
        where TException : Exception
    {
        var expectedType = TypeNames.Of(typeof(TException));

        if (Exception is null)
        {
            throw new ExpectationFailedException($"Expected the command to fail with '{expectedType}', got {Described(Events)}.");
        }

        if (Exception is not TException exception)
        {
            throw new ExpectationFailedException($"Expected the command to fail with '{expectedType}', but it failed with {Described(Exception)}", Exception);
        }

        if (matches is not null && !matches(exception))
        {
            throw new ExpectationFailedException($"Expected the command to fail with a matching '{expectedType}', but it failed with {Described(Exception)}", Exception);
        }

        return this;
    }

    /// <summary>
    /// Expects at least one event to match.
    /// </summary>
    /// <param name="matches">A function that tells whether an event matches.</param>
    /// <returns>The decision, to chain further assertions.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matches"/> is null.</exception>
    /// <exception cref="ExpectationFailedException">The command failed, or no event matched.</exception>
    public Decision<TCommand, TState> ThenSomeEvent(Func<IEvent, bool> matches)
    {
        ArgumentNullException.ThrowIfNull(matches);

        FailIfFailed("Expected events");

        if (!Events.Any(matches))
        {
            throw new ExpectationFailedException($"No event matched, got {Described(Events)}.");
        }

        return this;
    }

    /// <summary>
    /// Expects every event to match, and at least one event to be there.
    /// </summary>
    /// <param name="matches">A function that tells whether an event matches.</param>
    /// <returns>The decision, to chain further assertions.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matches"/> is null.</exception>
    /// <exception cref="ExpectationFailedException">The command failed, decided on no events, or an event did not match.</exception>
    public Decision<TCommand, TState> ThenEveryEvent(Func<IEvent, bool> matches)
    {
        ArgumentNullException.ThrowIfNull(matches);

        FailIfFailed("Expected events");

        if (Events.Count == 0)
        {
            throw new ExpectationFailedException($"Expected events, got {Described(Events)}.");
        }

        for (var index = 0; index < Events.Count; index++)
        {
            if (!matches(Events[index]))
            {
                throw new ExpectationFailedException($"The event at index {index} did not match; got {Described(Events)}.");
            }
        }

        return this;
    }

    /// <summary>
    /// Expects no event to match, which is how a test says that a command did not do something in
    /// particular.
    /// </summary>
    /// <param name="matches">A function that tells whether an event matches.</param>
    /// <returns>The decision, to chain further assertions.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="matches"/> is null.</exception>
    /// <exception cref="ExpectationFailedException">The command failed, or an event matched.</exception>
    public Decision<TCommand, TState> ThenNoEvent(Func<IEvent, bool> matches)
    {
        ArgumentNullException.ThrowIfNull(matches);

        FailIfFailed("Expected events");

        for (var index = 0; index < Events.Count; index++)
        {
            if (matches(Events[index]))
            {
                throw new ExpectationFailedException($"The event at index {index} matched, although no event should have; got {Described(Events)}.");
            }
        }

        return this;
    }

    /// <summary>
    /// Inspects the state the command was decided on, which is the state that
    /// <see cref="Fixture.Given"/> or <see cref="Fixture.GivenStored"/> built, and which makes it
    /// useful for testing upcasters. It runs whatever the decision is.
    /// </summary>
    /// <param name="inspect">A function that inspects the state, for example with the assertions of a test framework.</param>
    /// <returns>The decision, to chain further assertions.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inspect"/> is null.</exception>
    public Decision<TCommand, TState> ThenState(Action<TState> inspect)
    {
        ArgumentNullException.ThrowIfNull(inspect);

        inspect(_state);

        return this;
    }

    /// <summary>
    /// Expects the command to declare exactly the given preconditions, in this order, whatever the
    /// decision is. Two preconditions are the same if they are made the same way, and the database
    /// checks the same for them (see <see cref="Precondition"/>).
    /// </summary>
    /// <param name="expected">The preconditions to expect.</param>
    /// <returns>The decision, to chain further assertions.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="expected"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="expected"/> holds a precondition that is null.</exception>
    /// <exception cref="ExpectationFailedException">The command declares other preconditions.</exception>
    public Decision<TCommand, TState> ThenPreconditions(params IEnumerable<Precondition> expected)
    {
        ArgumentNullException.ThrowIfNull(expected);

        var expectedPreconditions = expected.ToArray();
        if (expectedPreconditions.Any(precondition => precondition is null))
        {
            throw new ArgumentException("The expected preconditions hold a precondition that is null.", nameof(expected));
        }

        // A command may return null although its type says otherwise, which declares none, and it
        // may declare a precondition that is null, which the store refuses, but which a test sees.
        var declared = (_command.Preconditions ?? []).ToArray();

        if (declared.Length != expectedPreconditions.Length)
        {
            var got = declared.Length == 0 ? "none" : $"{declared.Length}: {string.Join(", ", declared.Select(Described))}";

            throw new ExpectationFailedException($"Expected {Counted.Of(expectedPreconditions.Length, "precondition")}, got {got}.");
        }

        for (var index = 0; index < expectedPreconditions.Length; index++)
        {
            if (!expectedPreconditions[index].Equals(declared[index]))
            {
                throw new ExpectationFailedException(
                    $"The precondition at index {index} is {Described(declared[index])}, but {expectedPreconditions[index]} was expected.");
            }
        }

        return this;
    }

    internal static Decision<TCommand, TState> Decided(TCommand command, TState state, IReadOnlyList<IEvent> events, IReadOnlyList<EncodedEvent> encoded) =>
        new(command, state, events, encoded, null);

    internal static Decision<TCommand, TState> Refused(TCommand command, TState state, Exception exception) =>
        new(command, state, [], [], exception);

    private static string Described(Exception exception) => $"'{TypeNames.Of(exception.GetType())}': {exception.Message}";

    private static string Described(Precondition? precondition) => precondition?.ToString() ?? "null";

    private string Described(IReadOnlyList<IEvent> events) =>
        events.Count switch
        {
            0 => "no events",
            1 => $"1 event of the type {Quoted.Of(_encoded[0].Type)}",
            _ => $"{events.Count} events of the types {string.Join(", ", _encoded.Select(@event => Quoted.Of(@event.Type)))}",
        };

    // The exception of the command is kept as the inner one, as Given and ProjectAsync keep theirs,
    // so that a test runner shows where the decider failed, and not only what it said.
    private void FailIfFailed(string expectation)
    {
        if (Exception is not null)
        {
            throw new ExpectationFailedException($"{expectation}, but the command failed with {Described(Exception)}", Exception);
        }
    }
}
