using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace ArchitectureKit.AspNetCore;

// Answers a query: with its result, encoded as JSON of the application.
internal static class Queries
{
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
