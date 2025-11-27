using System.Text.Json;

namespace Pulse.Utils;

public static class HttpResponseExtensions
{
  public static async Task<T> GetContent<T>(
    this HttpResponseMessage responseMessage,
    CancellationToken cancellationToken
  )
  {
    var bodyJson = await responseMessage.Content.ReadAsStreamAsync(cancellationToken);

    return await JsonSerializer.DeserializeAsync<T>(
      bodyJson,
      cancellationToken: cancellationToken
    ) ?? throw new InvalidOperationException("Deserialization failed.");
  }
}
