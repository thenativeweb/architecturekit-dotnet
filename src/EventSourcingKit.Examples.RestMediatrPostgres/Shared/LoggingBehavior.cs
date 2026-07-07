using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.Logging;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Shared;

public class LoggingBehavior<TRequest, TResponse>(
    ILogger<LoggingBehavior<TRequest, TResponse>> logger
) : IPipelineBehavior<TRequest, TResponse> where TRequest : IBaseRequest
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken
    )
    {
        var requestName = typeof(TRequest).Name;

        logger.LogDebug($"Start handling {requestName}");

        var stopwatch = new Stopwatch();

        var result = await next(cancellationToken);

        stopwatch.Stop();

        logger.LogInformation($"Finished handling {requestName} in {stopwatch.ElapsedMilliseconds} ms");

        return result;
    }
}

