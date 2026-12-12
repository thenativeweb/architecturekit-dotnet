using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;
using Microsoft.AspNetCore.Http;

namespace ArchitectureKit.AspNetCore;

/// <summary>
/// The building blocks of an HTTP API on top of ArchitectureKit, for the handlers of an
/// application.
/// </summary>
public static class HttpApi
{
    /// <summary>
    /// The most bytes that the kit reads of the body of a request, which is 1 MiB.
    /// </summary>
    /// <remarks>
    /// A lower limit of the server, such as one that Kestrel or the <c>RequestSizeLimit</c> of an
    /// endpoint sets, applies as well, while a higher one does not lift this one.
    /// </remarks>
    public const int MaxRequestBody = 1_048_576;

    /// <summary>
    /// The name of the header in which a caller names the revision that a query waits for before it
    /// is answered, such as the one that a command answered with, so that the caller reads its own
    /// write.
    /// </summary>
    /// <remarks>
    /// A missing or empty header waits for nothing.
    /// </remarks>
    public const string WaitForRevisionHeader = "Wait-For-Revision";

    /// <summary>
    /// The name of the header in which a revisioned answer names the revision of the view that it
    /// shows (see <see cref="Reading.Revisioned"/>).
    /// </summary>
    public const string RevisionHeader = "Revision";

    /// <summary>
    /// Gets the longest time that a query waits for the revision that the caller names, unless its
    /// reading says otherwise, which is 5 seconds.
    /// </summary>
    public static TimeSpan DefaultWait { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets the status code that the kit answers an exception with.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It searches the exception and every exception it holds, as its inner exception or as one of
    /// the inner exceptions of an <see cref="AggregateException"/>, and checks the kinds in this
    /// order, so that the first row that matches wins:
    /// </para>
    /// <list type="table">
    /// <item><term>none</term><description>200</description></item>
    /// <item><term><see cref="UnauthorizedException"/></term><description>401</description></item>
    /// <item><term><see cref="ForbiddenException"/></term><description>403</description></item>
    /// <item><term><see cref="RequestTooLargeException"/></term><description>413</description></item>
    /// <item><term><see cref="UnsupportedMediaTypeException"/></term><description>415</description></item>
    /// <item><term><see cref="MalformedRequestException"/></term><description>400</description></item>
    /// <item><term><see cref="NotFoundException"/>, <see cref="NoItemsException"/></term><description>404</description></item>
    /// <item><term><see cref="DomainException"/></term><description>422</description></item>
    /// <item><term><see cref="OutcomeUnknownException"/></term><description>500</description></item>
    /// <item><term><see cref="NotCaughtUpException"/></term><description>500</description></item>
    /// <item><term><see cref="ConflictException"/></term><description>409</description></item>
    /// <item><term><see cref="TransientException"/></term><description>503</description></item>
    /// <item><term><see cref="TimeoutException"/></term><description>503</description></item>
    /// <item><term><see cref="OperationCanceledException"/></term><description>499</description></item>
    /// <item><term><see cref="PermanentException"/></term><description>500</description></item>
    /// <item><term><see cref="NotARevisionException"/>, <see cref="EmptyRangeException"/></term><description>400</description></item>
    /// <item><term>anything else</term><description>500</description></item>
    /// </list>
    /// <para>
    /// Only a <see cref="PermanentException"/> that the kit makes itself around a failure of what it
    /// calls, such as reading an event whose constructor throws a <see cref="DomainException"/>, is
    /// answered with 500 whatever it holds.
    /// </para>
    /// </remarks>
    /// <param name="exception">The exception to answer, or <see langword="null"/> for none.</param>
    /// <returns>The status code.</returns>
    public static int StatusFor(Exception? exception)
    {
        if (exception is null)
        {
            return StatusCodes.Status200OK;
        }

        // Without a request, whether the caller went away cannot be told, so a cancellation counts
        // as one by its type alone.
        return StatusTable.Decide(exception, hasCallerGoneAway: true).Status;
    }

    /// <summary>
    /// Handles a command in a handler of the application: determines the user, reads the body,
    /// turns both into a command, and executes it with the store, the same way the commands of
    /// the HTTP API do.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The user is determined as by <see cref="UserOfAsync{TUser}(HttpContext)"/>, and the body is
    /// read into <typeparamref name="TRequest"/> as by <see cref="BodyOfAsync{TBody}(HttpContext)"/>,
    /// in this order, so that a caller who is not allowed in learns nothing about the body, and
    /// <paramref name="toCommand"/> only gets a body that fits.
    /// </para>
    /// <para>
    /// A failure is thrown, to be answered with <see cref="RespondErrorAsync"/>. A failure after
    /// the request was turned into a command carries the command, which
    /// <see cref="Handled.TryGetCommand{TCommand}"/> gets from it. An unknown outcome, or a view
    /// that did not catch up, from <paramref name="toCommand"/> or the function for the user is no
    /// outcome of the command, so it is answered as any other internal failure.
    /// </para>
    /// </remarks>
    /// <typeparam name="TRequest">The type to read the body into.</typeparam>
    /// <typeparam name="TUser">The type of the user.</typeparam>
    /// <typeparam name="TCommand">The type of the command.</typeparam>
    /// <typeparam name="TState">The type of the state that the command is decided on.</typeparam>
    /// <param name="httpContext">The request to handle.</param>
    /// <param name="toCommand">Turns the request, its body, and its user into a command.</param>
    /// <param name="decider">Decides on the command.</param>
    /// <returns>The command, together with the events that it wrote.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="httpContext"/>, <paramref name="toCommand"/>, or <paramref name="decider"/>
    /// is <see langword="null"/>.
    /// </exception>
    public static Task<Handled<TCommand>> HandleAsync<TRequest, TUser, TCommand, TState>(
        HttpContext httpContext,
        Func<HttpContext, TRequest, TUser, TCommand> toCommand,
        Decider<TCommand, TState> decider)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(toCommand);
        ArgumentNullException.ThrowIfNull(decider);

        return Commands.HandleAsync(httpContext, Commands.Asynchronous(toCommand), decider);
    }

    /// <summary>
    /// Handles a command in a handler of the application, as
    /// <see cref="HandleAsync{TRequest, TUser, TCommand, TState}(HttpContext, Func{HttpContext, TRequest, TUser, TCommand}, Decider{TCommand, TState})"/>
    /// does, with a function that turns the request into a command asynchronously, such as one
    /// that asks a service for an ID.
    /// </summary>
    /// <typeparam name="TRequest">The type to read the body into.</typeparam>
    /// <typeparam name="TUser">The type of the user.</typeparam>
    /// <typeparam name="TCommand">The type of the command.</typeparam>
    /// <typeparam name="TState">The type of the state that the command is decided on.</typeparam>
    /// <param name="httpContext">The request to handle.</param>
    /// <param name="toCommand">
    /// Turns the request, its body, and its user into a command, and gets the token of the request.
    /// </param>
    /// <param name="decider">Decides on the command.</param>
    /// <returns>The command, together with the events that it wrote.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="httpContext"/>, <paramref name="toCommand"/>, or <paramref name="decider"/>
    /// is <see langword="null"/>.
    /// </exception>
    public static Task<Handled<TCommand>> HandleAsync<TRequest, TUser, TCommand, TState>(
        HttpContext httpContext,
        Func<HttpContext, TRequest, TUser, CancellationToken, Task<TCommand>> toCommand,
        Decider<TCommand, TState> decider)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(toCommand);
        ArgumentNullException.ThrowIfNull(decider);

        return Commands.HandleAsync(httpContext, toCommand, decider);
    }

    /// <summary>
    /// Asks a query in a handler of the application: determines the user, reads the body, turns both
    /// into a query, and returns its result, without writing anything to the response, as the
    /// queries of the HTTP API do before they answer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The user is determined as by <see cref="UserOfAsync{TUser}(HttpContext)"/>, and the body is
    /// read into <typeparamref name="TRequest"/> as by <see cref="BodyOfAsync{TBody}(HttpContext)"/>,
    /// in this order, so that a caller who is not allowed in learns nothing about the body, and
    /// <paramref name="toQuery"/> only gets a body that fits. Unlike a query of the HTTP API, the
    /// request may have any method, such as <c>GET</c> for a download that a browser starts.
    /// </para>
    /// <para>
    /// A failure is thrown as it is, to be answered with <see cref="RespondErrorAsync"/>, and the
    /// result with <see cref="RespondResultAsync{TResult}"/>. An unknown outcome, or a view that
    /// did not catch up, from <paramref name="toQuery"/> or the function for the user comes before
    /// the query, so it is answered as any other internal failure.
    /// </para>
    /// </remarks>
    /// <typeparam name="TRequest">The type to read the body into.</typeparam>
    /// <typeparam name="TUser">The type of the user.</typeparam>
    /// <typeparam name="TQuery">The type of the query.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="httpContext">The request that asks the query.</param>
    /// <param name="toQuery">Turns the request, its body, and its user into a query.</param>
    /// <param name="answer">Answers the query, with the token of <see cref="HttpContext.RequestAborted"/>.</param>
    /// <returns>The result of the query.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="httpContext"/>, <paramref name="toQuery"/>, or <paramref name="answer"/> is
    /// <see langword="null"/>.
    /// </exception>
    public static Task<TResult> AskAsync<TRequest, TUser, TQuery, TResult>(
        HttpContext httpContext,
        Func<HttpContext, TRequest, TUser, TQuery> toQuery,
        Func<TQuery, CancellationToken, Task<TResult>> answer)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(toQuery);
        ArgumentNullException.ThrowIfNull(answer);

        return Queries.AskAsync(httpContext, Queries.Asynchronous(toQuery), answer);
    }

    /// <summary>
    /// Asks a query in a handler of the application, as
    /// <see cref="AskAsync{TRequest, TUser, TQuery, TResult}(HttpContext, Func{HttpContext, TRequest, TUser, TQuery}, Func{TQuery, CancellationToken, Task{TResult}})"/>
    /// does, with a function that turns the request into a query asynchronously, such as one that
    /// asks a service for an ID.
    /// </summary>
    /// <typeparam name="TRequest">The type to read the body into.</typeparam>
    /// <typeparam name="TUser">The type of the user.</typeparam>
    /// <typeparam name="TQuery">The type of the query.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="httpContext">The request that asks the query.</param>
    /// <param name="toQuery">
    /// Turns the request, its body, and its user into a query, with the token of
    /// <see cref="HttpContext.RequestAborted"/>.
    /// </param>
    /// <param name="answer">Answers the query, with the token of <see cref="HttpContext.RequestAborted"/>.</param>
    /// <returns>The result of the query.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="httpContext"/>, <paramref name="toQuery"/>, or <paramref name="answer"/> is
    /// <see langword="null"/>.
    /// </exception>
    public static Task<TResult> AskAsync<TRequest, TUser, TQuery, TResult>(
        HttpContext httpContext,
        Func<HttpContext, TRequest, TUser, CancellationToken, Task<TQuery>> toQuery,
        Func<TQuery, CancellationToken, Task<TResult>> answer)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(toQuery);
        ArgumentNullException.ThrowIfNull(answer);

        return Queries.AskAsync(httpContext, toQuery, answer);
    }

    /// <summary>
    /// Answers a query that a handler of the application has built, the same way the queries of the
    /// HTTP API do once they have built theirs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Without a reading, it answers the query, and answers with its result, as
    /// <see cref="RespondResultAsync{TResult}"/> does. With a reading, it first waits for the
    /// revision that the caller names in <c>Wait-For-Revision</c>, as
    /// <see cref="AwaitAsync"/> does. A revisioned reading (see <see cref="Reading.Revisioned"/>)
    /// then reads the revision of the view, and answers with <c>304 Not Modified</c> if the caller
    /// names the tag of the answer in <c>If-None-Match</c>, and with the result, its revision in the
    /// header <c>Revision</c>, and its tag in the header <c>ETag</c> otherwise.
    /// </para>
    /// <para>
    /// The tag is built from the revision, the path and the query string of the request, the query
    /// with every one of its fields, and what the reading varies with. A view that has seen nothing
    /// has no revision, and a query that holds a function, a pointer, or itself cannot be written
    /// down, so its answer goes without a tag.
    /// </para>
    /// <para>
    /// Answering is the last step of a handler, so a failure is answered as well, as
    /// <see cref="RespondErrorAsync"/> does, rather than thrown.
    /// </para>
    /// </remarks>
    /// <typeparam name="TQuery">The type of the query.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="httpContext">The request to answer.</param>
    /// <param name="query">The query.</param>
    /// <param name="answer">Answers the query, with the token of <see cref="HttpContext.RequestAborted"/>.</param>
    /// <param name="reading">How the query reads its view, or <see langword="null"/> for a query that does not wait.</param>
    /// <returns>A task that completes once the answer is written.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="httpContext"/> or <paramref name="answer"/> is <see langword="null"/>.
    /// </exception>
    public static Task AnswerAsync<TQuery, TResult>(
        HttpContext httpContext,
        TQuery query,
        Func<TQuery, CancellationToken, Task<TResult>> answer,
        Reading? reading = null)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(answer);

        return Queries.AnswerAsync(httpContext, query, answer, reading);
    }

    /// <summary>
    /// Waits for the revision that the caller names in <c>Wait-For-Revision</c> (see
    /// <see cref="WaitForRevisionHeader"/>), for at most the given time, in a handler of the
    /// application that reads its own writes, as the queries of the HTTP API do.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It returns once the view has reached the revision, and at once if the caller names none.
    /// Running out of time is no failure, since the caller is answered with the view as it is. Only
    /// a revision that is not one is refused, with a <see cref="MalformedRequestException"/> that
    /// holds a <see cref="NotARevisionException"/>, since that is a mistake of the request rather
    /// than a slow projection. Any other failure of the view is thrown as it is.
    /// </para>
    /// <para>
    /// The time is measured with the <see cref="TimeProvider"/> of the application, if it registers
    /// one, and with <see cref="TimeProvider.System"/> otherwise.
    /// </para>
    /// </remarks>
    /// <param name="httpContext">The request to wait for.</param>
    /// <param name="view">The view that the request reads.</param>
    /// <param name="wait">
    /// The longest time to wait, or <see langword="null"/> for <see cref="DefaultWait"/>.
    /// </param>
    /// <returns>A task that completes once the view has reached the revision, or the time has run out.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="httpContext"/> or <paramref name="view"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="wait"/> is negative, or longer than .NET waits for, which is 2^32-2
    /// milliseconds.
    /// </exception>
    /// <exception cref="MalformedRequestException">The caller names a value that is not a revision.</exception>
    /// <exception cref="OperationCanceledException">The request ended before the view reached the revision.</exception>
    public static Task AwaitAsync(HttpContext httpContext, IRevisioned view, TimeSpan? wait = null)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(view);

        return Queries.AwaitAsync(httpContext, view, Waits.Checked(wait));
    }

    /// <summary>
    /// Answers with a result, such as the one of a query, as JSON, with the status 200.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The result is encoded with the JSON options of the application, which
    /// <c>ConfigureHttpJsonOptions</c> sets, as ASP.NET Core encodes a result that a handler
    /// returns, other than a string or an <see cref="IResult"/>: by its declared type, unless it
    /// has a type derived from that one, which is encoded with all of its fields, while a
    /// polymorphic declared type decides itself.
    /// </para>
    /// <para>
    /// The result is encoded in full before anything is written. A result that cannot be encoded,
    /// such as one that holds a number that JSON does not know, is a mistake of the application,
    /// which is answered with 500 and logged. So is a task, which would not be awaited, an
    /// asynchronous sequence, which would have to be collected first, and an <see cref="IResult"/>,
    /// which would be encoded rather than executed.
    /// </para>
    /// </remarks>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="httpContext">The request to answer.</param>
    /// <param name="result">The result.</param>
    /// <returns>A task that completes once the answer is written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="httpContext"/> is <see langword="null"/>.</exception>
    public static Task RespondResultAsync<TResult>(HttpContext httpContext, TResult result)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        return Queries.RespondResultAsync(httpContext, result);
    }

    /// <summary>
    /// Answers a command that succeeded with the revision of its write, as
    /// <c>{"revision":"..."}</c>, with the status 200.
    /// </summary>
    /// <remarks>
    /// The revision is the highest ID among the events that the command wrote, which a reader
    /// passes in <c>Wait-For-Revision</c> to see the write in a view. A command that wrote nothing
    /// is answered with an empty revision.
    /// </remarks>
    /// <param name="httpContext">The request to answer.</param>
    /// <param name="written">The events that the command wrote.</param>
    /// <returns>A task that completes once the answer is written.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="httpContext"/> or <paramref name="written"/> is <see langword="null"/>.
    /// </exception>
    public static Task RespondAsync(HttpContext httpContext, IEnumerable<Event> written)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(written);

        return KitAnswer.WriteRevisionAsync(httpContext, Revision.Of(written));
    }

    /// <summary>
    /// Answers an exception in the format of the kit, as <c>{"message":"..."}</c>, with the status
    /// that <see cref="StatusFor"/> gives, and logs what the message leaves out.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A failure that the caller can fix, such as a <see cref="MalformedRequestException"/> or a
    /// <see cref="DomainException"/>, is answered with the text of the exception that decided the
    /// status, and is not logged. A refusal with 401 or 409, or a 404 for a
    /// <see cref="NoItemsException"/>, is answered with a fixed text, since its details may name
    /// internals, and logged as information. Every status of 500 and above is answered with a
    /// fixed text, and logged as an error: an unknown outcome and a view that did not catch up
    /// with texts of their own, which tell the caller not to simply try again.
    /// </para>
    /// <para>
    /// An <see cref="OperationCanceledException"/> is answered with 499, and not logged, only if
    /// the caller went away, that is, if <see cref="HttpContext.RequestAborted"/> ended, and not
    /// by a timeout of the request. Any other cancellation is a failure of the server, and is
    /// answered with 503.
    /// </para>
    /// </remarks>
    /// <param name="httpContext">The request to answer.</param>
    /// <param name="exception">The exception to answer.</param>
    /// <returns>A task that completes once the answer is written.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="httpContext"/> or <paramref name="exception"/> is <see langword="null"/>.
    /// </exception>
    public static Task RespondErrorAsync(HttpContext httpContext, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        return Failures.AnswerAsync(httpContext, exception);
    }

    /// <summary>
    /// Determines who is asking, with the function that
    /// <see cref="HttpApiServiceCollectionExtensions.AddHttpApi{TUser}"/> registered for the type
    /// <typeparamref name="TUser"/>, the same way the commands and queries of the HTTP API do.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Use it in a handler of your own, such as a stream, a download, or a page, so that it treats
    /// callers exactly like the routes the kit wires up.
    /// </para>
    /// <para>
    /// An exception of the function comes back as it is, so that it keeps its status. An
    /// <see cref="OutcomeUnknownException"/> or a <see cref="NotCaughtUpException"/> comes back
    /// marked, so that <see cref="RespondErrorAsync"/> answers it as an internal server error,
    /// rather than as a request that may have succeeded, or that has, since neither a command nor a
    /// query has run yet.
    /// </para>
    /// </remarks>
    /// <typeparam name="TUser">The type of the user.</typeparam>
    /// <param name="httpContext">The request to determine the user of.</param>
    /// <returns>The user.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="httpContext"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// No function that determines a user of the type <typeparamref name="TUser"/> is registered.
    /// </exception>
    public static Task<TUser> UserOfAsync<TUser>(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        return UserOfAsync(httpContext, UserFunction<TUser>.Of(httpContext.RequestServices));
    }

    /// <summary>
    /// Reads the body of a request as JSON, strictly, the same way the commands and queries of the
    /// HTTP API do.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The request has to say that its body is <c>application/json</c>, or else it is an
    /// <see cref="UnsupportedMediaTypeException"/>. A body of more than
    /// <see cref="MaxRequestBody"/> bytes, or of more than a lower limit of the server, is a
    /// <see cref="RequestTooLargeException"/>, and one that cannot be read, or that does not fit
    /// <typeparamref name="TBody"/>, is a <see cref="MalformedRequestException"/>, whose message
    /// says why in words of the kit.
    /// </para>
    /// <para>
    /// If <typeparamref name="TBody"/> is <see cref="NoBody"/>, the request is read without a body
    /// instead (see <see cref="NoBody"/>).
    /// </para>
    /// </remarks>
    /// <typeparam name="TBody">The type to decode the body into.</typeparam>
    /// <param name="httpContext">The request to read the body of.</param>
    /// <returns>The body.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="httpContext"/> is <see langword="null"/>.</exception>
    public static Task<TBody> BodyOfAsync<TBody>(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        return Bodies.OfAsync<TBody>(httpContext);
    }

    private static async Task<TUser> UserOfAsync<TUser>(HttpContext httpContext, UserFunction<TUser> userFunction)
    {
        try
        {
            return await userFunction.UserFromAsync(httpContext).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            BeforeRunning.Mark(exception);

            throw;
        }
    }
}
