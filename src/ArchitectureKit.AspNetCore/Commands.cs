using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ArchitectureKit.AspNetCore;

// Handles a command: determines the user, reads the body, turns both into a command, and executes
// it. The user comes first, so that a caller who is not allowed in learns nothing about the body,
// and the function that turns the request into a command only gets a body that fits.
internal static class Commands
{
    public static RequestDelegate Route<TRequest, TUser, TCommand, TState>(
        Func<HttpContext, TRequest, TUser, CancellationToken, Task<TCommand>> toCommand,
        Decider<TCommand, TState> decider,
        Func<Handled<TCommand>, CancellationToken, Task<object?>>? adding)
        where TCommand : ICommand =>
        async httpContext =>
        {
            Handled<TCommand> handled;
            try
            {
                handled = await HandleAsync(httpContext, toCommand, decider).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                await Failures.AnswerAsync(httpContext, exception).ConfigureAwait(false);

                return;
            }

            object? fields = null;
            if (adding is not null)
            {
                try
                {
                    fields = await adding(handled, httpContext.RequestAborted).ConfigureAwait(false);
                }
                catch (Exception exception) when (StatusTable.HasStatusOfItsOwn(exception))
                {
                    // The command has succeeded, which the caller has to learn, so that it does
                    // not simply try again, together with the revision to read its own write with.
                    // A value that came with the failure cannot be told from one that did not, so
                    // the answer has no fields at all.
                    Failures.LogIncompleteAnswer(httpContext, exception);
                }
                catch (Exception exception)
                {
                    await Failures.AnswerAsync(httpContext, exception).ConfigureAwait(false);

                    return;
                }
            }

            JsonElement? encodedFields;
            try
            {
                encodedFields = AnswerFields.Encode(httpContext, fields);
            }
            catch (InvalidOperationException exception)
            {
                await Failures.AnswerInternalAsync(httpContext, exception).ConfigureAwait(false);

                return;
            }

            await KitAnswer.WriteRevisionAsync(httpContext, Revision.Of(handled.Events), encodedFields).ConfigureAwait(false);
        };

    // A function that turns a request into a command synchronously, as one that does so
    // asynchronously, so that both take the same way. It throws when it is called, rather than
    // returning a faulted task, which makes no difference to the await that calls it.
    public static Func<HttpContext, TRequest, TUser, CancellationToken, Task<TCommand>> Asynchronous<TRequest, TUser, TCommand>(
        Func<HttpContext, TRequest, TUser, TCommand> toCommand) =>
        (httpContext, request, user, _) => Task.FromResult(toCommand(httpContext, request, user));

    // The same for a function that adds fields to the answer, which may be left out.
    public static Func<Handled<TCommand>, CancellationToken, Task<object?>>? Asynchronous<TCommand>(
        Func<Handled<TCommand>, object?>? adding) =>
        adding is null ? null : (handled, _) => Task.FromResult(NotATask(adding(handled)));

    // A function that returns a task without being asynchronous binds to the synchronous adding
    // rather than the asynchronous one, and its task would be encoded instead of its result: one
    // that is done would send its internals to the caller, and reading the result of one that is
    // still running would block the request. So a task is refused, as fields that cannot be used
    // are, rather than awaited, which would hide the mistake, and would not cancel with the request.
    private static object? NotATask(object? fields)
    {
        var isValueTask = fields is ValueTask || (fields?.GetType() is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(ValueTask<>));
        if (fields is Task || isValueTask)
        {
            throw new InvalidOperationException("The fields of the answer to a command must not be a task, which would not be awaited; use the overload that takes a CancellationToken instead.");
        }

        return fields;
    }

    public static async Task<Handled<TCommand>> HandleAsync<TRequest, TUser, TCommand, TState>(
        HttpContext httpContext,
        Func<HttpContext, TRequest, TUser, CancellationToken, Task<TCommand>> toCommand,
        Decider<TCommand, TState> decider)
        where TCommand : ICommand
    {
        var user = await HttpApi.UserOfAsync<TUser>(httpContext).ConfigureAwait(false);
        var request = await Bodies.OfAsync<TRequest>(httpContext).ConfigureAwait(false);
        var command = await ToCommandAsync(httpContext, request, user, toCommand).ConfigureAwait(false);

        // The command is handed out with a failure as well, since a handler may want to answer with
        // something that it holds, such as an ID that it made up.
        try
        {
            // An application whose commands all run elsewhere, or a test of its queries, needs no
            // store, so a missing one fails the command, and not the start of the application.
            var store = httpContext.RequestServices.GetService<Store>()
                ?? throw new InvalidOperationException("The HTTP API has no store to execute the command with; register one with AddArchitectureKit.");

            var events = await store.ExecuteAsync(decider, command, httpContext.RequestAborted).ConfigureAwait(false);

            return new Handled<TCommand>(command, events);
        }
        catch (Exception exception)
        {
            Handled.Attach(exception, command);

            throw;
        }
    }

    private static async Task<TCommand> ToCommandAsync<TRequest, TUser, TCommand>(
        HttpContext httpContext,
        TRequest request,
        TUser user,
        Func<HttpContext, TRequest, TUser, CancellationToken, Task<TCommand>> toCommand)
    {
        try
        {
            return await toCommand(httpContext, request, user, httpContext.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            BeforeRunning.Mark(exception);

            throw;
        }
    }
}
