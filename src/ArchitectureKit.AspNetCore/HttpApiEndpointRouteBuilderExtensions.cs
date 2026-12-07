using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ArchitectureKit.AspNetCore;

/// <summary>
/// Maps the commands and queries of an HTTP API on top of ArchitectureKit to endpoints of ASP.NET
/// Core.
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
    /// <para>
    /// Once the command succeeded, <paramref name="adding"/> may add fields to the answer, next to
    /// the revision, such as an ID that the command made up. They are encoded with the JSON options
    /// of the application, and have to be a JSON object without a key <c>revision</c>, which the
    /// kit adds itself, or <see langword="null"/> for none. Fields that cannot be used are a mistake
    /// of the application, and answered with 500. If <paramref name="adding"/> fails with an
    /// exception that has a status of its own (see <see cref="HttpApi.StatusFor"/>), the command has
    /// succeeded nonetheless, so it is answered with the revision alone, and the failure is logged.
    /// Any other exception is a mistake of the application, and answered with 500.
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
    /// <param name="adding">
    /// Adds fields to the answer, next to the revision, once the command succeeded, or
    /// <see langword="null"/> for none.
    /// </param>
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
        Decider<TCommand, TState> decider,
        Func<Handled<TCommand>, object?>? adding = null)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(toCommand);

        return Map(endpoints, method, pattern, Commands.Asynchronous(toCommand), decider, Commands.Asynchronous(adding));
    }

    /// <summary>
    /// Maps a command to an endpoint, as
    /// <see cref="MapCommand{TRequest, TUser, TCommand, TState}(IEndpointRouteBuilder, string, string, Func{HttpContext, TRequest, TUser, TCommand}, Decider{TCommand, TState}, Func{Handled{TCommand}, object})"/>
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
    /// <param name="adding">
    /// Adds fields to the answer, next to the revision, once the command succeeded, or
    /// <see langword="null"/> for none.
    /// </param>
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
        Decider<TCommand, TState> decider,
        Func<Handled<TCommand>, object?>? adding = null)
        where TCommand : ICommand
    {
        return Map(endpoints, method, pattern, toCommand, decider, Commands.Asynchronous(adding));
    }

    /// <summary>
    /// Maps a command to an endpoint, as
    /// <see cref="MapCommand{TRequest, TUser, TCommand, TState}(IEndpointRouteBuilder, string, string, Func{HttpContext, TRequest, TUser, TCommand}, Decider{TCommand, TState}, Func{Handled{TCommand}, object})"/>
    /// does, with a function that adds fields to the answer asynchronously, such as one that reads
    /// them from a view.
    /// </summary>
    /// <typeparam name="TRequest">The type to read the body into.</typeparam>
    /// <typeparam name="TUser">The type of the user.</typeparam>
    /// <typeparam name="TCommand">The type of the command.</typeparam>
    /// <typeparam name="TState">The type of the state that the command is decided on.</typeparam>
    /// <param name="endpoints">The endpoints to add the command to.</param>
    /// <param name="method">The HTTP method of the command, such as <c>POST</c>.</param>
    /// <param name="pattern">The route pattern of the command.</param>
    /// <param name="toCommand">Turns the request, its body, and its user into a command.</param>
    /// <param name="decider">Decides on the command.</param>
    /// <param name="adding">
    /// Adds fields to the answer, next to the revision, once the command succeeded, and gets the
    /// token of the request.
    /// </param>
    /// <returns>A builder to configure the endpoint further.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="endpoints"/>, <paramref name="method"/>, <paramref name="pattern"/>,
    /// <paramref name="toCommand"/>, <paramref name="decider"/>, or <paramref name="adding"/> is <see langword="null"/>.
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
        Decider<TCommand, TState> decider,
        Func<Handled<TCommand>, CancellationToken, Task<object?>> adding)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(toCommand);
        ArgumentNullException.ThrowIfNull(adding);

        return Map(endpoints, method, pattern, Commands.Asynchronous(toCommand), decider, adding);
    }

    /// <summary>
    /// Maps a command to an endpoint, as
    /// <see cref="MapCommand{TRequest, TUser, TCommand, TState}(IEndpointRouteBuilder, string, string, Func{HttpContext, TRequest, TUser, TCommand}, Decider{TCommand, TState}, Func{Handled{TCommand}, object})"/>
    /// does, with a function that turns the request into a command asynchronously, and one that
    /// adds fields to the answer asynchronously.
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
    /// <param name="adding">
    /// Adds fields to the answer, next to the revision, once the command succeeded, and gets the
    /// token of the request.
    /// </param>
    /// <returns>A builder to configure the endpoint further.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="endpoints"/>, <paramref name="method"/>, <paramref name="pattern"/>,
    /// <paramref name="toCommand"/>, <paramref name="decider"/>, or <paramref name="adding"/> is <see langword="null"/>.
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
        Decider<TCommand, TState> decider,
        Func<Handled<TCommand>, CancellationToken, Task<object?>> adding)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(adding);

        return Map(endpoints, method, pattern, toCommand, decider, adding);
    }

    /// <summary>
    /// Maps a query to an endpoint for the method <c>QUERY</c>, which determines the user, reads
    /// the body, turns both into a query, and answers it with its result, as JSON.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The query is built as by
    /// <see cref="HttpApi.AskAsync{TRequest, TUser, TQuery, TResult}(HttpContext, Func{HttpContext, TRequest, TUser, TQuery}, Func{TQuery, CancellationToken, Task{TResult}})"/>,
    /// and answered as by
    /// <see cref="HttpApi.AnswerAsync{TQuery, TResult}(HttpContext, TQuery, Func{TQuery, CancellationToken, Task{TResult}}, Reading?)"/>,
    /// with the reading, or, if it fails, as by <see cref="HttpApi.RespondErrorAsync"/>.
    /// </para>
    /// <para>
    /// A query is only ever asked with <c>QUERY</c>, which HTTP knows to change nothing, while it
    /// carries a body, as <c>GET</c> does not. ASP.NET Core answers a request with any other method
    /// with <c>405 Method Not Allowed</c>. A query that a browser asks on its own, such as a
    /// download, needs a handler of the application, with
    /// <see cref="HttpApi.AskAsync{TRequest, TUser, TQuery, TResult}(HttpContext, Func{HttpContext, TRequest, TUser, TQuery}, Func{TQuery, CancellationToken, Task{TResult}})"/>.
    /// </para>
    /// </remarks>
    /// <typeparam name="TRequest">The type to read the body into.</typeparam>
    /// <typeparam name="TUser">The type of the user.</typeparam>
    /// <typeparam name="TQuery">The type of the query.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="endpoints">The endpoints to add the query to.</param>
    /// <param name="pattern">The route pattern of the query.</param>
    /// <param name="toQuery">Turns the request, its body, and its user into a query.</param>
    /// <param name="answer">Answers the query, with the token of <see cref="HttpContext.RequestAborted"/>.</param>
    /// <param name="reading">
    /// How the query reads its view (see <see cref="Reading.Revisioned"/> and
    /// <see cref="Reading.Awaiting"/>), or <see langword="null"/> for a query that does not wait.
    /// </param>
    /// <returns>A builder to configure the endpoint further.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="endpoints"/>, <paramref name="pattern"/>, <paramref name="toQuery"/>, or
    /// <paramref name="answer"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// No function determines a user of type <typeparamref name="TUser"/>, with
    /// <c>AddHttpApi</c>, or with <c>AddPublicHttpApi</c> for <see cref="NoUser"/>.
    /// </exception>
    public static IEndpointConventionBuilder MapQuery<TRequest, TUser, TQuery, TResult>(
        this IEndpointRouteBuilder endpoints,
        [StringSyntax("Route")] string pattern,
        Func<HttpContext, TRequest, TUser, TQuery> toQuery,
        Func<TQuery, CancellationToken, Task<TResult>> answer,
        Reading? reading = null)
    {
        ArgumentNullException.ThrowIfNull(toQuery);

        return MapQuery(endpoints, pattern, Queries.Asynchronous(toQuery), answer, reading);
    }

    /// <summary>
    /// Maps a query to an endpoint for the method <c>QUERY</c>, as
    /// <see cref="MapQuery{TRequest, TUser, TQuery, TResult}(IEndpointRouteBuilder, string, Func{HttpContext, TRequest, TUser, TQuery}, Func{TQuery, CancellationToken, Task{TResult}}, Reading?)"/>
    /// does, with a function that turns the request into a query asynchronously, such as one that
    /// asks a service for an ID.
    /// </summary>
    /// <typeparam name="TRequest">The type to read the body into.</typeparam>
    /// <typeparam name="TUser">The type of the user.</typeparam>
    /// <typeparam name="TQuery">The type of the query.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="endpoints">The endpoints to add the query to.</param>
    /// <param name="pattern">The route pattern of the query.</param>
    /// <param name="toQuery">
    /// Turns the request, its body, and its user into a query, with the token of
    /// <see cref="HttpContext.RequestAborted"/>.
    /// </param>
    /// <param name="answer">Answers the query, with the token of <see cref="HttpContext.RequestAborted"/>.</param>
    /// <param name="reading">
    /// How the query reads its view (see <see cref="Reading.Revisioned"/> and
    /// <see cref="Reading.Awaiting"/>), or <see langword="null"/> for a query that does not wait.
    /// </param>
    /// <returns>A builder to configure the endpoint further.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="endpoints"/>, <paramref name="pattern"/>, <paramref name="toQuery"/>, or
    /// <paramref name="answer"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// No function determines a user of type <typeparamref name="TUser"/>, with
    /// <c>AddHttpApi</c>, or with <c>AddPublicHttpApi</c> for <see cref="NoUser"/>.
    /// </exception>
    public static IEndpointConventionBuilder MapQuery<TRequest, TUser, TQuery, TResult>(
        this IEndpointRouteBuilder endpoints,
        [StringSyntax("Route")] string pattern,
        Func<HttpContext, TRequest, TUser, CancellationToken, Task<TQuery>> toQuery,
        Func<TQuery, CancellationToken, Task<TResult>> answer,
        Reading? reading = null)
    {
        // Every argument is checked for null before anything else, as for a command.
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(toQuery);
        ArgumentNullException.ThrowIfNull(answer);
        _ = UserFunction<TUser>.Of(endpoints.ServiceProvider);

        return endpoints.MapMethods(pattern, [HttpMethods.Query], Queries.Route(toQuery, answer, reading));
    }

    // Every argument is checked for null before anything else, since the other checks may depend
    // on them, and a missing argument is the first mistake to name.
    private static IEndpointConventionBuilder Map<TRequest, TUser, TCommand, TState>(
        IEndpointRouteBuilder endpoints,
        string method,
        string pattern,
        Func<HttpContext, TRequest, TUser, CancellationToken, Task<TCommand>> toCommand,
        Decider<TCommand, TState> decider,
        Func<Handled<TCommand>, CancellationToken, Task<object?>>? adding)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(toCommand);
        ArgumentNullException.ThrowIfNull(decider);
        RequireMethodThatMayChangeSomething(method);
        _ = UserFunction<TUser>.Of(endpoints.ServiceProvider);

        return endpoints.MapMethods(pattern, [method], Commands.Route(toCommand, decider, adding));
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
