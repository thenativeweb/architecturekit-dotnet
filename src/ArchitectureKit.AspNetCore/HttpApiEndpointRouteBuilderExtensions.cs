using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ArchitectureKit.AspNetCore;

/// <summary>
/// Maps the commands, queries, and health checks of an HTTP API on top of ArchitectureKit to
/// endpoints of ASP.NET Core.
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
    /// of the application, and answered with 500. If <paramref name="adding"/> throws an exception,
    /// whichever it is, the command has succeeded nonetheless, so it is answered with the revision
    /// alone, and the exception is logged, since a caller that took a failure for a reason to send
    /// the command again would store its events twice.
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
    /// <see langword="null"/> for none. It must not return a task; for an asynchronous one, pass one
    /// that takes the token of the request, as <c>async (handled, cancellationToken)</c> does. Its
    /// fields must not be an <see cref="IResult"/>, which would be encoded rather than executed.
    /// </param>
    /// <returns>A builder to configure the endpoint further.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="endpoints"/>, <paramref name="method"/>, <paramref name="pattern"/>,
    /// <paramref name="toCommand"/>, or <paramref name="decider"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="method"/> is empty, not a valid HTTP method, <c>*</c>, which accepts every
    /// method, or a method that must not change anything, which are <c>GET</c>, <c>HEAD</c>,
    /// <c>OPTIONS</c>, and <c>QUERY</c>, whatever their case.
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
    /// <see langword="null"/> for none. It must not return a task; for an asynchronous one, pass one
    /// that takes the token of the request, as <c>async (handled, cancellationToken)</c> does. Its
    /// fields must not be an <see cref="IResult"/>, which would be encoded rather than executed.
    /// </param>
    /// <returns>A builder to configure the endpoint further.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="endpoints"/>, <paramref name="method"/>, <paramref name="pattern"/>,
    /// <paramref name="toCommand"/>, or <paramref name="decider"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="method"/> is empty, not a valid HTTP method, <c>*</c>, which accepts every
    /// method, or a method that must not change anything, which are <c>GET</c>, <c>HEAD</c>,
    /// <c>OPTIONS</c>, and <c>QUERY</c>, whatever their case.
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
    /// token of the request. The fields must not be a task, which would not be awaited, nor an
    /// <see cref="IResult"/>, which would be encoded rather than executed.
    /// </param>
    /// <returns>A builder to configure the endpoint further.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="endpoints"/>, <paramref name="method"/>, <paramref name="pattern"/>,
    /// <paramref name="toCommand"/>, <paramref name="decider"/>, or <paramref name="adding"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="method"/> is empty, not a valid HTTP method, <c>*</c>, which accepts every
    /// method, or a method that must not change anything, which are <c>GET</c>, <c>HEAD</c>,
    /// <c>OPTIONS</c>, and <c>QUERY</c>, whatever their case.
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
    /// token of the request. The fields must not be a task, which would not be awaited, nor an
    /// <see cref="IResult"/>, which would be encoded rather than executed.
    /// </param>
    /// <returns>A builder to configure the endpoint further.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="endpoints"/>, <paramref name="method"/>, <paramref name="pattern"/>,
    /// <paramref name="toCommand"/>, <paramref name="decider"/>, or <paramref name="adding"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="method"/> is empty, not a valid HTTP method, <c>*</c>, which accepts every
    /// method, or a method that must not change anything, which are <c>GET</c>, <c>HEAD</c>,
    /// <c>OPTIONS</c>, and <c>QUERY</c>, whatever their case.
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
    /// <exception cref="ArgumentException">
    /// <typeparamref name="TResult"/> is a task, which would not be awaited, as for an <c>async</c>
    /// function that returns a task without awaiting it, an asynchronous sequence, which cannot be
    /// encoded, or an <see cref="IResult"/>, which would be encoded rather than executed.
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
    /// <exception cref="ArgumentException">
    /// <typeparamref name="TResult"/> is a task, which would not be awaited, as for an <c>async</c>
    /// function that returns a task without awaiting it, an asynchronous sequence, which cannot be
    /// encoded, or an <see cref="IResult"/>, which would be encoded rather than executed.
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

        // A result that is an asynchronous sequence would fail on every request, so it fails when
        // it is mapped. It is checked before a task, so that a configured one gets its own text.
        if (AsynchronousSequenceType.Is(typeof(TResult)))
        {
            throw new ArgumentException(Queries.AsynchronousSequenceResultText, nameof(answer));
        }

        // A result of a task type would fail on every request as well, so it fails here, too. It
        // comes from an asynchronous function that returns a task without awaiting it, for which
        // C# takes the task as the result.
        if (TaskType.Is(typeof(TResult)))
        {
            throw new ArgumentException(Queries.TaskResultText, nameof(answer));
        }

        // A result that is an IResult would fail on every request as well, so it fails here, too.
        if (HttpResultType.Is(typeof(TResult)))
        {
            throw new ArgumentException(Queries.HttpResultText, nameof(answer));
        }

        _ = UserFunction<TUser>.Of(endpoints.ServiceProvider);

        return endpoints.MapMethods(pattern, [HttpMethods.Query], Queries.Route(toQuery, answer, reading));
    }

    /// <summary>
    /// Maps an endpoint that answers whether the application can serve requests, judged by the
    /// projections that are registered with the container, so that an orchestrator such as
    /// Kubernetes only sends requests once the views are built.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It answers <c>200 OK</c> once every projection has caught up, and
    /// <c>503 Service Unavailable</c> while one of them has not caught up for the first time yet,
    /// also if it reconnects because the database cannot be reached at the start, or once one of
    /// them has stopped. A projection that reconnects after it has caught up keeps the application
    /// ready: its view is behind, but consistent, and every instance shares the database it waits
    /// for, so taking them all out would answer nothing instead of something that is behind.
    /// Without any projection, the application is ready.
    /// </para>
    /// <para>
    /// The answer is JSON that must not be cached, and that tells where each projection stands, by
    /// its name, but not why it reconnects or has stopped, since the reason may name internal
    /// addresses:
    /// <c>{"isReady":true,"projections":{"catalog":{"phase":"live","since":"2026-12-07T10:00:00Z","hasCaughtUp":true,"attempts":0,"revision":"42"}}}</c>.
    /// The endpoint answers any method, and asks for no user.
    /// </para>
    /// <para>
    /// The projections are those registered with <c>AddProjection</c>,
    /// <c>AddResumableProjection</c>, and <c>AddTransactionalProjection</c>, whose runs the
    /// application starts once it starts (see <see cref="DependencyInjection.ProjectionRuns"/>).
    /// It lists them by the names they were given with <see cref="ProjectionOptions.Name"/>. Until
    /// the runs are started, which a <see cref="WebApplication"/> does before its server takes the
    /// first request, the projections have not caught up, so the application is not ready, but
    /// alive, and none of them is listed yet.
    /// </para>
    /// </remarks>
    /// <param name="endpoints">The endpoints to add the endpoint to.</param>
    /// <param name="pattern">The route pattern of the endpoint, such as <c>/health/ready</c>.</param>
    /// <returns>A builder to configure the endpoint further.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="endpoints"/> or <paramref name="pattern"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A projection that is registered with the container has no name, or two of them have the
    /// same name.
    /// </exception>
    public static IEndpointConventionBuilder MapReadiness(this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string pattern)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(pattern);

        return endpoints.Map(pattern, Health.Registered(endpoints.ServiceProvider, Health.Readiness));
    }

    /// <summary>
    /// Maps an endpoint that answers whether the application can serve requests, as
    /// <see cref="MapReadiness(IEndpointRouteBuilder, string)"/> does, but judged by the given
    /// runs, such as those started with <see cref="Store.StartProjection"/>.
    /// </summary>
    /// <remarks>
    /// The endpoint keeps a list of its own, so that changing the given one later does not change
    /// what it watches. It takes that list when it is mapped, so a list made from the runs of the
    /// container, such as with <c>Where</c>, holds none of them, since they are started only once
    /// the application starts.
    /// </remarks>
    /// <param name="endpoints">The endpoints to add the endpoint to.</param>
    /// <param name="pattern">The route pattern of the endpoint, such as <c>/health/ready</c>.</param>
    /// <param name="runs">The runs to judge by.</param>
    /// <returns>A builder to configure the endpoint further.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="endpoints"/>, <paramref name="pattern"/>, or <paramref name="runs"/> is
    /// <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="runs"/> are the runs of the projections that are registered with the
    /// container (see <see cref="DependencyInjection.ProjectionRuns"/>), or hold
    /// <see langword="null"/>, a run without a name, or two runs of the same name.
    /// </exception>
    public static IEndpointConventionBuilder MapReadiness(this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string pattern, IEnumerable<ProjectionRun> runs)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(runs);

        return endpoints.Map(pattern, Health.Given(runs, Health.Readiness));
    }

    /// <summary>
    /// Maps an endpoint that answers whether the application is alive, judged by the projections
    /// that are registered with the container, so that an orchestrator such as Kubernetes restarts
    /// it once a projection has stopped.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It answers <c>200 OK</c> as long as every projection runs, even while it catches up or
    /// reconnects, since a restart would only start that over, and
    /// <c>503 Service Unavailable</c> once one of them has stopped: its view never changes again,
    /// and a restart builds it anew, with a configuration that may have been fixed in the
    /// meantime. Without any projection, the application is alive.
    /// </para>
    /// <para>
    /// The answer, the projections, and their names are those of
    /// <see cref="MapReadiness(IEndpointRouteBuilder, string)"/>, with the key <c>isAlive</c>
    /// instead of <c>isReady</c>.
    /// </para>
    /// </remarks>
    /// <param name="endpoints">The endpoints to add the endpoint to.</param>
    /// <param name="pattern">The route pattern of the endpoint, such as <c>/health/alive</c>.</param>
    /// <returns>A builder to configure the endpoint further.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="endpoints"/> or <paramref name="pattern"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A projection that is registered with the container has no name, or two of them have the
    /// same name.
    /// </exception>
    public static IEndpointConventionBuilder MapLiveness(this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string pattern)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(pattern);

        return endpoints.Map(pattern, Health.Registered(endpoints.ServiceProvider, Health.Liveness));
    }

    /// <summary>
    /// Maps an endpoint that answers whether the application is alive, as
    /// <see cref="MapLiveness(IEndpointRouteBuilder, string)"/> does, but judged by the given runs,
    /// such as those started with <see cref="Store.StartProjection"/>.
    /// </summary>
    /// <remarks>
    /// The endpoint keeps a list of its own, so that changing the given one later does not change
    /// what it watches. It takes that list when it is mapped, so a list made from the runs of the
    /// container, such as with <c>Where</c>, holds none of them, since they are started only once
    /// the application starts.
    /// </remarks>
    /// <param name="endpoints">The endpoints to add the endpoint to.</param>
    /// <param name="pattern">The route pattern of the endpoint, such as <c>/health/alive</c>.</param>
    /// <param name="runs">The runs to judge by.</param>
    /// <returns>A builder to configure the endpoint further.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="endpoints"/>, <paramref name="pattern"/>, or <paramref name="runs"/> is
    /// <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="runs"/> are the runs of the projections that are registered with the
    /// container (see <see cref="DependencyInjection.ProjectionRuns"/>), or hold
    /// <see langword="null"/>, a run without a name, or two runs of the same name.
    /// </exception>
    public static IEndpointConventionBuilder MapLiveness(this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string pattern, IEnumerable<ProjectionRun> runs)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(runs);

        return endpoints.Map(pattern, Health.Given(runs, Health.Liveness));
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
    //
    // A method that is not a token as HTTP defines it is refused, since no request can carry it,
    // so its endpoint would never be reached. This is what happens when the method and the route
    // pattern are swapped, which ASP.NET Core takes the other way round, so the message says which
    // one comes first.
    //
    // The method * is a token, but ASP.NET Core takes it as every method, GET included, so it is
    // refused as well. It is what a pattern without a method is in Go, which Route refuses there.
    private static void RequireMethodThatMayChangeSomething(string method)
    {
        if (string.IsNullOrWhiteSpace(method))
        {
            throw new ArgumentException("The method of a command has to be given, such as POST.", nameof(method));
        }

        if (!method.All(IsTokenCharacter))
        {
            throw new ArgumentException($"The method of a command has to be a valid HTTP method, such as POST, not '{method}'; it comes before the route pattern.", nameof(method));
        }

        if (method == "*")
        {
            throw new ArgumentException("The method of a command has to be one that may change something, such as POST, not '*', which accepts every method, GET included.", nameof(method));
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

    // The characters of a token, as RFC 9110 defines them in section 5.6.2 (tchar): letters and
    // digits of ASCII, and a few marks, but no separators, such as slashes, braces, or spaces.
    private static bool IsTokenCharacter(char character) =>
        char.IsAsciiLetterOrDigit(character) || "!#$%&'*+-.^_`|~".Contains(character, StringComparison.Ordinal);
}
