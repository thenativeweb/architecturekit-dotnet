using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ArchitectureKit.Testing;

/// <summary>
/// Holds the state a decider decides on, which <see cref="Fixture.Given"/> or
/// <see cref="Fixture.GivenStored"/> built.
/// </summary>
/// <typeparam name="TCommand">The type of the commands the decider decides on.</typeparam>
/// <typeparam name="TState">The type of the state the decider decides on.</typeparam>
public sealed class Fixture<TCommand, TState>
    where TCommand : ICommand
{
    private readonly Decider<TCommand, TState> _decider;

    private readonly TState _state;

    internal Fixture(Decider<TCommand, TState> decider, TState state)
    {
        _decider = decider;
        _state = state;
    }

    /// <summary>
    /// Lets the decider decide on the command, given the state, as the store would.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Like <see cref="Store.ExecuteAsync"/>, it first checks the preconditions the command
    /// declares (see <see cref="Precondition.Check"/>) and its subject, and the decider does not
    /// decide on a command they refuse. It then refuses an event that is null, an event the state
    /// of the decider has no rule for, since the state could not read the subject any more, and an
    /// event whose data cannot be written as JSON. As the store does, it checks all events for null
    /// first, then all of them for a rule, and writes them as JSON last.
    /// </para>
    /// <para>
    /// The decision then holds the exception the store would throw, so that the assertions that
    /// expect events fail, naming the cause, and <see cref="Decision{TCommand, TState}.ThenFailed"/>
    /// matches it. An exception of the decider ends up in the decision as well.
    /// </para>
    /// </remarks>
    /// <param name="command">The command to decide on.</param>
    /// <param name="cancellationToken">A token to cancel deciding with, which the decider gets.</param>
    /// <returns>The decision.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is null.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled while the decider decided.</exception>
    public async Task<Decision<TCommand, TState>> WhenAsync(TCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        string subject;
        try
        {
            Precondition.Check(command);
            subject = CommandSubjects.Of(command);
        }
        catch (Exception exception) when (exception is PermanentException or NotARevisionException)
        {
            return Decision<TCommand, TState>.Refused(command, _state, exception);
        }

        IReadOnlyList<IEvent> events;
        try
        {
            // A decider of a caller without nullable reference types may return null, which
            // decides on no events, as an empty list does, as with the store.
            events = await _decider.DecideAsync(command, _state, cancellationToken).ConfigureAwait(false) ?? [];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The test was canceled, so it ends, rather than asserting on a decision that was
            // never made.
            throw;
        }
        catch (Exception exception)
        {
            return Decision<TCommand, TState>.Refused(command, _state, exception);
        }

        try
        {
            return Decision<TCommand, TState>.Decided(command, _state, events, DecidedEvents.Encode(subject, events, _decider.State));
        }
        catch (PermanentException exception)
        {
            return Decision<TCommand, TState>.Refused(command, _state, exception);
        }
    }
}
