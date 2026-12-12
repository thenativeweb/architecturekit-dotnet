using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using EventSourcingDb.Types;

namespace ArchitectureKit.AspNetCore;

/// <summary>
/// Gets the command that a request was turned into from a failure of
/// <see cref="HttpApi.HandleAsync{TRequest, TUser, TCommand, TState}(Microsoft.AspNetCore.Http.HttpContext, Func{Microsoft.AspNetCore.Http.HttpContext, TRequest, TUser, TCommand}, Decider{TCommand, TState})"/>.
/// </summary>
public static class Handled
{
    // The command is kept next to the exception, rather than in an exception around it, so that its
    // type and its text stay as they are, a catch of the application still matches it, and it
    // survives being wrapped by the application. It is kept in a table of its own, rather than in
    // the data of the exception, which error reporters and loggers such as Sentry and
    // Serilog.Exceptions write out, so that the command, which may hold personal data of the
    // request, does not end up there. The table holds the exception weakly, so that the command
    // goes away with it.
    private static readonly ConditionalWeakTable<Exception, object> _commands = new();

    /// <summary>
    /// Gets the command that a request was turned into, if the failure came after that, so that a
    /// handler can answer with something that the command holds, such as an ID that it made up.
    /// </summary>
    /// <remarks>
    /// The command is found wherever the failure is, also within another exception, as its inner
    /// exception or as one of the inner exceptions of an <see cref="AggregateException"/>. The
    /// command is attached to the exception itself, so throw a new exception for every refusal: one
    /// that is shared between requests carries the command of the request that came last.
    /// </remarks>
    /// <typeparam name="TCommand">The type of the command.</typeparam>
    /// <param name="exception">The failure.</param>
    /// <param name="command">The command, if the failure carries one of the type.</param>
    /// <returns>Whether the failure carries a command of the type.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.</exception>
    public static bool TryGetCommand<TCommand>(Exception exception, [MaybeNullWhen(false)] out TCommand command)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (StatusTable.Find(exception, candidate => CommandOf(candidate) is TCommand) is { } carrying &&
            CommandOf(carrying) is TCommand found)
        {
            command = found;

            return true;
        }

        command = default;

        return false;
    }

    internal static Exception Attach<TCommand>(Exception exception, TCommand command)
    {
        // A command that is null is none, so it takes away the one that the exception carried
        // before, as a command replaces the one before it.
        if (command is null)
        {
            _commands.Remove(exception);

            return exception;
        }

        _commands.AddOrUpdate(exception, command);

        return exception;
    }

    private static object? CommandOf(Exception exception) =>
        _commands.TryGetValue(exception, out var command) ? command : null;
}

/// <summary>
/// A command that was executed, together with the events that it wrote, as
/// <see cref="HttpApi.HandleAsync{TRequest, TUser, TCommand, TState}(Microsoft.AspNetCore.Http.HttpContext, Func{Microsoft.AspNetCore.Http.HttpContext, TRequest, TUser, TCommand}, Decider{TCommand, TState})"/>
/// returns it.
/// </summary>
/// <remarks>
/// It is a public record, so that a test can build one. Two that are built alike are still not
/// equal, since their lists of events are compared by reference, so check the command and the
/// events instead.
/// </remarks>
/// <typeparam name="TCommand">The type of the command.</typeparam>
/// <param name="Command">The command that was executed.</param>
/// <param name="Events">The events that the command wrote, which may be none.</param>
public sealed record Handled<TCommand>(TCommand Command, IReadOnlyList<Event> Events);
