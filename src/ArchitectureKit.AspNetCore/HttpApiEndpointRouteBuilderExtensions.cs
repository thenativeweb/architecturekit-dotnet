using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ArchitectureKit.AspNetCore;

/// <summary>
/// Maps the commands of an HTTP API on top of ArchitectureKit to endpoints of ASP.NET Core.
/// </summary>
public static class HttpApiEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps a command to an endpoint, which determines the user, reads the body, turns both into a
    /// command, executes it, and answers with the revision of its write, as
    /// <c>{"revision":"..."}</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The request is handled as by
    /// <see cref="HttpApi.HandleAsync{TRequest, TUser, TCommand, TState}(HttpContext, Func{HttpContext, TRequest, TUser, TCommand}, Decider{TCommand, TState})"/>,
    /// and answered as by <see cref="HttpApi.RespondAsync"/>, or, if it fails, as by
    /// <see cref="HttpApi.RespondErrorAsync"/>.
    /// </para>
    /// </remarks>
    /// <typeparam name="TRequest">The type to read the body into.</typeparam>
    /// <typeparam name="TUser">The type of the user.</typeparam>
    /// <typeparam name="TCommand">The type of the command.</typeparam>
    /// <typeparam name="TState">The type of the state that the command is decided on.</typeparam>
    /// <param name="endpoints">The endpoints to add the command to.</param>
    /// <param name="method">The HTTP method of the command, such as <c>POST</c>.</param>
    /// <param name="pattern">The route pattern of the command.</param>
    /// <param name="toCommand">Turns the request, its body, and its user into a command.</param>
    /// <param name="decider">Decides on the command.</param>
    /// <returns>A builder to configure the endpoint further.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="endpoints"/>, <paramref name="method"/>, <paramref name="pattern"/>,
    /// <paramref name="toCommand"/>, or <paramref name="decider"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="method"/> is empty, or a method that must not change anything, which are
    /// <c>GET</c>, <c>HEAD</c>, <c>OPTIONS</c>, and <c>QUERY</c>, whatever their case.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// No function that determines a user of the type <typeparamref name="TUser"/> is registered.
    /// </exception>
    public static IEndpointConventionBuilder MapCommand<TRequest, TUser, TCommand, TState>(
        this IEndpointRouteBuilder endpoints,
        string method,
        [StringSyntax("Route")] string pattern,
        Func<HttpContext, TRequest, TUser, TCommand> toCommand,
        Decider<TCommand, TState> decider)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(toCommand);

        return MapCommand(endpoints, method, pattern, Commands.Asynchronous(toCommand), decider);
    }

    /// <summary>
    /// Maps a command to an endpoint, as
    /// <see cref="MapCommand{TRequest, TUser, TCommand, TState}(IEndpointRouteBuilder, string, string, Func{HttpContext, TRequest, TUser, TCommand}, Decider{TCommand, TState})"/>
    /// does, with a function that turns the request into a command asynchronously, such as one
    /// that asks a service for an ID.
    /// </summary>
    /// <typeparam name="TRequest">The type to read the body into.</typeparam>
    /// <typeparam name="TUser">The type of the user.</typeparam>
    /// <typeparam name="TCommand">The type of the command.</typeparam>
    /// <typeparam name="TState">The type of the state that the command is decided on.</typeparam>
    /// <param name="endpoints">The endpoints to add the command to.</param>
    /// <param name="method">The HTTP method of the command, such as <c>POST</c>.</param>
    /// <param name="pattern">The route pattern of the command.</param>
    /// <param name="toCommand">
    /// Turns the request, its body, and its user into a command, and gets the token of the request.
    /// </param>
    /// <param name="decider">Decides on the command.</param>
    /// <returns>A builder to configure the endpoint further.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="endpoints"/>, <paramref name="method"/>, <paramref name="pattern"/>,
    /// <paramref name="toCommand"/>, or <paramref name="decider"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="method"/> is empty, or a method that must not change anything, which are
    /// <c>GET</c>, <c>HEAD</c>, <c>OPTIONS</c>, and <c>QUERY</c>, whatever their case.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// No function that determines a user of the type <typeparamref name="TUser"/> is registered.
    /// </exception>
    public static IEndpointConventionBuilder MapCommand<TRequest, TUser, TCommand, TState>(
        this IEndpointRouteBuilder endpoints,
        string method,
        [StringSyntax("Route")] string pattern,
        Func<HttpContext, TRequest, TUser, CancellationToken, Task<TCommand>> toCommand,
        Decider<TCommand, TState> decider)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(toCommand);
        ArgumentNullException.ThrowIfNull(decider);
        RequireMethodThatMayChangeSomething(method);
        _ = UserFunction<TUser>.Of(endpoints.ServiceProvider);

        return endpoints.MapMethods(pattern, [method], Commands.Route(toCommand, decider));
    }

    // ASP.NET Core matches a method whatever its case, so a safe method is refused whatever its
    // case, too. Any other method is taken as it is, including one of its own, such as ARCHIVE,
    // since HTTP allows them.
    private static void RequireMethodThatMayChangeSomething(string method)
    {
        if (string.IsNullOrWhiteSpace(method))
        {
            throw new ArgumentException("The method of a command has to be given, such as POST.", nameof(method));
        }

        string[] safeMethods = [HttpMethods.Get, HttpMethods.Head, HttpMethods.Options, HttpMethods.Query];
        var safeMethod = Array.Find(safeMethods, candidate => string.Equals(candidate, method, StringComparison.OrdinalIgnoreCase));
        if (safeMethod is not null)
        {
            throw new ArgumentException(
                $"The method of a command has to be one that may change something, such as POST, not '{method}', since {safeMethod} must not change anything.",
                nameof(method));
        }
    }
}
