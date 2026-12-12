using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ArchitectureKit;

/// <summary>
/// Creates deciders, which connect a state with the decision made on it.
/// </summary>
public static class Decider
{
    /// <summary>
    /// Creates a decider that decides on the given state with the given function. For every
    /// command, the store reads the state of the subject of the command, and the function returns
    /// the events to write, or throws a <see cref="DomainException"/> if the command is refused.
    /// </summary>
    /// <remarks>
    /// The types of the command and the state come from the arguments, so that none of them has to
    /// be given, as in
    /// <c>Decider.For(bookState, (BorrowBook command, Book book) => [new BookBorrowed(command.ReaderId)])</c>.
    /// A method passed by its name, such as <c>Decide</c>, gives C# nothing to infer the type of the
    /// command from, so the call fails with CS0411. Since C# takes either all type arguments of a
    /// call or none, give both, as in <c>Decider.For&lt;AcquireBook, Book&gt;(bookState, Decide)</c>.
    /// </remarks>
    /// <typeparam name="TCommand">The type of the command.</typeparam>
    /// <typeparam name="TState">The type of the state.</typeparam>
    /// <param name="state">The state the decider decides on.</param>
    /// <param name="decide">The function that decides on a command, given the state.</param>
    /// <returns>The decider.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> or <paramref name="decide"/> is null.</exception>
    public static Decider<TCommand, TState> For<TCommand, TState>(State<TState> state, Func<TCommand, TState, IReadOnlyList<IEvent>> decide)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(decide);

        return new Decider<TCommand, TState>(state, (command, current, _) => Task.FromResult(decide(command, current)));
    }

    /// <summary>
    /// Creates a decider that decides on the given state with the given asynchronous function, for
    /// a decision that has to wait for something, such as a service it asks. Otherwise, it works
    /// like the synchronous one.
    /// </summary>
    /// <typeparam name="TCommand">The type of the command.</typeparam>
    /// <typeparam name="TState">The type of the state.</typeparam>
    /// <param name="state">The state the decider decides on.</param>
    /// <param name="decide">The function that decides on a command, given the state and the token of the caller.</param>
    /// <returns>The decider.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> or <paramref name="decide"/> is null.</exception>
    public static Decider<TCommand, TState> For<TCommand, TState>(
        State<TState> state,
        Func<TCommand, TState, CancellationToken, Task<IReadOnlyList<IEvent>>> decide)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(decide);

        return new Decider<TCommand, TState>(state, decide);
    }
}

/// <summary>
/// A decider, which connects a state with the decision made on it. Create one with
/// <see cref="Decider.For{TCommand, TState}(State{TState}, Func{TCommand, TState, IReadOnlyList{IEvent}})"/>.
/// </summary>
/// <typeparam name="TCommand">The type of the command.</typeparam>
/// <typeparam name="TState">The type of the state.</typeparam>
public sealed class Decider<TCommand, TState> where TCommand : ICommand
{
    private readonly Func<TCommand, TState, CancellationToken, Task<IReadOnlyList<IEvent>>> _decide;

    internal Decider(State<TState> state, Func<TCommand, TState, CancellationToken, Task<IReadOnlyList<IEvent>>> decide)
    {
        State = state;
        _decide = decide;
    }

    /// <summary>
    /// Gets the state the decider decides on.
    /// </summary>
    public State<TState> State { get; }

    /// <summary>
    /// Decides on a command, given the state, with the function the decider was created with, and
    /// returns what that function returns.
    /// </summary>
    /// <remarks>
    /// An exception of the function, such as a <see cref="DomainException"/> that refuses the
    /// command, is part of the returned task, also for a synchronous function, and passes
    /// unchanged.
    /// </remarks>
    /// <param name="command">The command.</param>
    /// <param name="state">The state of the subject of the command.</param>
    /// <param name="cancellationToken">The token to cancel the decision with, which an asynchronous function is given.</param>
    /// <returns>The events to write.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is null.</exception>
    public Task<IReadOnlyList<IEvent>> DecideAsync(TCommand command, TState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return DecideCoreAsync(command, state, cancellationToken);
    }

    // Awaiting the function makes an exception that a synchronous one throws part of the task, as
    // it is for an asynchronous one, while the command is checked before.
    private async Task<IReadOnlyList<IEvent>> DecideCoreAsync(TCommand command, TState state, CancellationToken cancellationToken) =>
        await _decide(command, state, cancellationToken).ConfigureAwait(false);
}
