using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace ArchitectureKit.AspNetCore;

// Answers a query: determines the user, reads the body, turns both into a query, and answers it
// with its result, encoded as JSON of the application. The user comes first, so that a caller who
// is not allowed in learns nothing about the body, and the function that turns the request into a
// query only gets a body that fits.
internal static class Queries
{
    // A function that turns a request into a query synchronously, as one that does so
    // asynchronously, so that both take the same way, as for a command.
    public static Func<HttpContext, TRequest, TUser, CancellationToken, Task<TQuery>> Asynchronous<TRequest, TUser, TQuery>(
        Func<HttpContext, TRequest, TUser, TQuery> toQuery) =>
        (httpContext, request, user, _) => Task.FromResult(toQuery(httpContext, request, user));

    public static async Task<TResult> AskAsync<TRequest, TUser, TQuery, TResult>(
        HttpContext httpContext,
        Func<HttpContext, TRequest, TUser, CancellationToken, Task<TQuery>> toQuery,
        Func<TQuery, CancellationToken, Task<TResult>> answer)
    {
        var query = await ToQueryAsync(httpContext, toQuery).ConfigureAwait(false);

        return await answer(query, httpContext.RequestAborted).ConfigureAwait(false);
    }

    // Determines the user, reads the body, and turns both into a query, which is what a query route
    // does before it waits for the view.
    public static async Task<TQuery> ToQueryAsync<TRequest, TUser, TQuery>(
        HttpContext httpContext,
        Func<HttpContext, TRequest, TUser, CancellationToken, Task<TQuery>> toQuery)
    {
        var user = await HttpApi.UserOfAsync<TUser>(httpContext).ConfigureAwait(false);
        var request = await Bodies.OfAsync<TRequest>(httpContext).ConfigureAwait(false);

        try
        {
            return await toQuery(httpContext, request, user, httpContext.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            BeforeRunning.Mark(exception);

            throw;
        }
    }

    public static async Task RespondResultAsync<TResult>(HttpContext httpContext, TResult result)
    {
        // The result is encoded in full before anything is written, so that a result that cannot
        // be encoded still gets an answer of its own. It is a mistake of the application, whatever
        // the encoding threw, since that belongs to the encoding, and not to the request.
        byte[] encoded;
        try
        {
            encoded = ApplicationJson.Encode(httpContext, result);
        }
        catch (Exception exception)
        {
            await Failures.AnswerInternalAsync(httpContext, new InvalidOperationException("The result could not be encoded.", exception)).ConfigureAwait(false);

            return;
        }

        await KitAnswer.WriteJsonAsync(httpContext, encoded).ConfigureAwait(false);
    }
}
