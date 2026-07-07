using System.Diagnostics;
using System.Threading.Tasks;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Shared;

public class LoggerFilter<T>(
    ILogger<LoggerFilter<T>> logger
) : IFilter<ConsumeContext<T>> where T : class
{
    public void Probe(ProbeContext context)
    {
        context.CreateFilterScope("logging");
    }

    public async Task Send(ConsumeContext<T> context, IPipe<ConsumeContext<T>> next)
    {
        var requestName = context.Message.GetType().Name;

        logger.LogDebug("Start handling {requestName}", requestName);

        var stopwatch = new Stopwatch();

        await next.Send(context);

        stopwatch.Stop();

        logger.LogInformation("Finished handling {requestName} in {ms} ms", requestName, stopwatch.ElapsedMilliseconds);
    }
}
