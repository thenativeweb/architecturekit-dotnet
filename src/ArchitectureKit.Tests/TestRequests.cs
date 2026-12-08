using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Xunit;

namespace ArchitectureKit.Tests;

// Sends requests to an application under test, and reads its answers as the kit writes them.
public static class TestRequests
{
    public static Task<HttpResponseMessage> SendAsync(WebApplication application, string method, string path, string? body = null, params (string Name, string Value)[] headers) =>
        SendAsync(application, method, path, body, "application/json", headers);

    // A body that claims to be of the given media type, such as one that is no JSON.
    public static async Task<HttpResponseMessage> SendAsync(WebApplication application, string method, string path, string? body, string mediaType, params (string Name, string Value)[] headers)
    {
        using var client = application.GetTestClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, mediaType);
        }

        // A header that is given twice is sent twice, as two lines, rather than as one list.
        foreach (var (name, value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public static Task<string> BodyOf(HttpResponseMessage response) =>
        response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

    // A header as the server wrote it, or null without one, since HttpClient writes the directives
    // of Cache-Control in an order of its own, and keeps the quotes of an ETag apart from it.
    public static string? HeaderOf(HttpResponseMessage response, string name) =>
        response.Headers.NonValidated.TryGetValues(name, out var values) ? values.ToString() : null;

    public static string? CacheControlOf(HttpResponseMessage response) =>
        HeaderOf(response, "Cache-Control");

    public static JsonSerializerOptions OptionsOf(WebApplication application) =>
        application.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;

    // A value as the kit writes it into a body: in JSON, with the options of the application, and
    // with a line break at its end.
    public static string JsonOf<TValue>(WebApplication application, TValue value) =>
        JsonSerializer.Serialize(value, OptionsOf(application)) + "\n";

    public static string MessageOf(WebApplication application, string message) =>
        JsonOf(application, new { message });

    public static IReadOnlyList<FakeLogRecord> Logs(WebApplication application) =>
        application.Services.GetFakeLogCollector().GetSnapshot().Where(log => log.Category == "ArchitectureKit.AspNetCore.HttpApi").ToList();
}
