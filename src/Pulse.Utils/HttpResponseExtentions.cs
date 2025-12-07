using System.Text.Json;

namespace Pulse.Utils;

public static class HttpResponseExtensions
{
    public static async Task<T> GetContent<T>(
        this HttpResponseMessage responseMessage,
        CancellationToken cancellationToken
    )
    {
        var bodyJson = await responseMessage.Content.ReadAsStringAsync(cancellationToken);

        return JsonSerializer.Deserialize<T>(
            bodyJson,
            JsonSerializerOptions.Web
        ) ?? throw new InvalidOperationException("Deserialization failed.");
    }
}

