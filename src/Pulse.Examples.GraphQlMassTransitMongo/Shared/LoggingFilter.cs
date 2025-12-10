using System.Diagnostics;
using MassTransit;

namespace Pulse.Examples.GraphQlMassTransitMongo.Shared;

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

        logger.LogDebug($"Start handling {requestName}");

        var stopwatch = new Stopwatch();

        await next.Send(context);

        stopwatch.Stop();

        logger.LogInformation($"Finished handling {requestName} in {stopwatch.ElapsedMilliseconds} ms");
    }
}
