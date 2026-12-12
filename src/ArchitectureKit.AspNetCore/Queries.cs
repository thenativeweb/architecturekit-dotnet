using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ArchitectureKit.AspNetCore;

// Answers a query: determines the user, reads the body, turns both into a query, and answers it
// with its result, encoded as JSON of the application. The user comes first, so that a caller who
// is not allowed in learns nothing about the body, and the function that turns the request into a
// query only gets a body that fits.
internal static class Queries
{
    // The text for a result that is a task, which MapQuery refuses when its type is one, and the
    // answer refuses when the result is one at runtime, such as behind a declared type of object.
    public const string TaskResultText = "The result must not be a task, which would not be awaited; await it before answering with it.";

    // The text for a result that is an asynchronous sequence, which is refused in the same places
    // as a task.
    public const string AsynchronousSequenceResultText = "The result must not be an asynchronous sequence, which cannot be encoded; collect it before answering with it, for example with ToListAsync.";

    // The text for a result that is an IResult, which is refused in the same places as a task.
    public const string HttpResultText = "The result must not be an IResult, which would be encoded rather than executed; for another status code, throw the exception that stands for it, such as a NotFoundException.";

    // A function that turns a request into a query synchronously, as one that does so
    // asynchronously, so that both take the same way, as for a command.
    public static Func<HttpContext, TRequest, TUser, CancellationToken, Task<TQuery>> Asynchronous<TRequest, TUser, TQuery>(
        Func<HttpContext, TRequest, TUser, TQuery> toQuery) =>
        (httpContext, request, user, _) => Task.FromResult(toQuery(httpContext, request, user));

    public static RequestDelegate Route<TRequest, TUser, TQuery, TResult>(
        Func<HttpContext, TRequest, TUser, CancellationToken, Task<TQuery>> toQuery,
        Func<TQuery, CancellationToken, Task<TResult>> answer,
        Reading? reading) =>
        async httpContext =>
        {
            TQuery query;
            try
            {
                query = await ToQueryAsync(httpContext, toQuery).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                await Failures.AnswerAsync(httpContext, exception).ConfigureAwait(false);

                return;
            }

            await AnswerAsync(httpContext, query, answer, reading).ConfigureAwait(false);
        };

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

    public static async Task AwaitAsync(HttpContext httpContext, IRevisioned view, TimeSpan wait)
    {
        // As in every other language of the kit, the first header counts, if the caller sends more
        // than one.
        var revisions = httpContext.Request.Headers[HttpApi.WaitForRevisionHeader];
        var revision = revisions.Count > 0 ? revisions[0] : null;
        if (string.IsNullOrEmpty(revision))
        {
            return;
        }

        // A revision that is not one is a mistake of the request, which would otherwise wait for
        // the full time, and then answer as if nothing were wrong. It is refused as a malformed
        // request, which holds the reason, as in every other language of the kit.
        try
        {
            Revision.Parse(revision);
        }
        catch (NotARevisionException exception)
        {
            throw new MalformedRequestException(exception.Message, exception);
        }

        var timeProvider = httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        using var timeout = new CancellationTokenSource(wait, timeProvider);
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(httpContext.RequestAborted, timeout.Token);

        try
        {
            await view.WaitForAsync(revision, waiting.Token).ConfigureAwait(false);
        }

        // The end of the request is the cause, whatever the view made of it, such as a view in a
        // database that reports it in words of its own, and nobody waits for the answer anymore.
        catch (Exception) when (httpContext.RequestAborted.IsCancellationRequested)
        {
            httpContext.RequestAborted.ThrowIfCancellationRequested();
        }

        // Running out of time is no failure, since the caller is answered with the view as it is,
        // whatever the view made of it.
        catch (Exception) when (timeout.IsCancellationRequested)
        {
        }
    }

    // Answers a query that is built already: waits for the revision that the caller names, reads
    // the revision of the view, and answers with 304 if the caller holds the answer already, or with
    // the result, as the reading says. Answering is the last step of a handler, so a failure is
    // answered as well, rather than thrown.
    public static async Task AnswerAsync<TQuery, TResult>(
        HttpContext httpContext,
        TQuery query,
        Func<TQuery, CancellationToken, Task<TResult>> answer,
        Reading? reading)
    {
        string? revision = null;
        string? tag = null;
        TResult result;
        try
        {
            if (reading is not null)
            {
                await AwaitAsync(httpContext, reading.View, reading.Wait).ConfigureAwait(false);

                // An awaiting reading tags nothing, so it answers as a query without a reading does,
                // without reading the revision.
                if (reading.IsRevisioned)
                {
                    // The revision is read once, after waiting, and before the answer, so if the
                    // projection moves on in between, the answer may be newer than its tag. The tag
                    // can only understate it then, which is harmless: a caller that sends it again
                    // gets a full answer once more, never 304 for a state that it has not seen.
                    revision = await reading.View.GetRevisionAsync(httpContext.RequestAborted).ConfigureAwait(false);
                    tag = EntityTags.Of(httpContext, revision, query, reading.Varies);

                    if (revision is not null && tag is not null && EntityTags.AreHeldBy(httpContext, tag))
                    {
                        KitAnswer.WriteUnchanged(httpContext, revision, tag);

                        return;
                    }
                }
            }

            result = await answer(query, httpContext.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await Failures.AnswerAsync(httpContext, exception).ConfigureAwait(false);

            return;
        }

        await RespondResultAsync(httpContext, result, revision, tag).ConfigureAwait(false);
    }

    // Answers with a result, and with the revision that it shows and its tag, if there are any.
    public static async Task RespondResultAsync<TResult>(HttpContext httpContext, TResult result, string? revision = null, string? tag = null)
    {
        if (result is not null && AsynchronousSequenceType.Is(result.GetType()))
        {
            await Failures.AnswerInternalAsync(httpContext, new InvalidOperationException(AsynchronousSequenceResultText)).ConfigureAwait(false);

            return;
        }

        if (result is not null && TaskType.Is(result.GetType()))
        {
            await Failures.AnswerInternalAsync(httpContext, new InvalidOperationException(TaskResultText)).ConfigureAwait(false);

            return;
        }

        if (result is not null && HttpResultType.Is(result.GetType()))
        {
            await Failures.AnswerInternalAsync(httpContext, new InvalidOperationException(HttpResultText)).ConfigureAwait(false);

            return;
        }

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

        // The revision comes only with the result, so that a result that cannot be encoded is
        // answered without the revision of an answer that never came.
        await KitAnswer.WriteJsonAsync(httpContext, encoded, revision, tag).ConfigureAwait(false);
    }
}
