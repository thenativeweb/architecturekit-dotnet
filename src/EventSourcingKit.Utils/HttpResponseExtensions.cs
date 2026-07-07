using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EventSourcingKit.Utils;

public static class HttpResponseExtensions
{
    public static async Task<T> GetContent<T>(
        this HttpResponseMessage responseMessage,
        CancellationToken cancellationToken
    )
    {
        var bodyJson = await responseMessage.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        return JsonSerializer.Deserialize<T>(
            bodyJson,
            JsonSerializerOptions.Web
        ) ?? throw new InvalidOperationException("Deserialization failed.");
    }
}

