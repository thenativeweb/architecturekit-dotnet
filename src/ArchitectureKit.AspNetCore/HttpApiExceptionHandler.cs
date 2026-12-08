using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace ArchitectureKit.AspNetCore;

// Answers an exception that a handler of the application did not catch, as RespondErrorAsync does
// (see HttpApiServiceCollectionExtensions.AddHttpApiExceptionHandler). It handles every exception,
// since RespondErrorAsync has an answer for every one.
internal sealed class HttpApiExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // The middleware clears the endpoint before it calls the handlers, so that a handler that
        // runs the request once more is routed anew. This one answers right away, so it puts the
        // endpoint back, and the failure is logged with the route that the request took.
        if (httpContext.GetEndpoint() is null && httpContext.Features.Get<IExceptionHandlerFeature>()?.Endpoint is { } endpoint)
        {
            httpContext.SetEndpoint(endpoint);
        }

        await Failures.AnswerAsync(httpContext, exception).ConfigureAwait(false);

        return true;
    }
}
