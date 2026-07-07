using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
namespace EventSourcingKit.Tests.TestSetup;

public class RetryOnceAfterDelegatingHandler(int delayInMs) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        int attempt = 0;
        while (true)
        {
            try
            {
                return await base.SendAsync(request, cancellationToken);
            }
            catch (Exception) when (attempt < 2)
            {
                attempt++;
                await Task.Delay(delayInMs, cancellationToken);
            }
        }
    }
}
