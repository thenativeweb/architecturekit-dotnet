using System;
using System.Buffers;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ArchitectureKit.AspNetCore;

// Writes the answers of the kit: JSON without a charset, since JSON is UTF-8 anyway, and ending
// with a line feed, as in every other language of the kit.
internal static class KitAnswer
{
    // The forms of the kit have fixed keys, so they are written by hand rather than serialized,
    // which keeps them apart from the naming policy and the type resolvers of the application. Only
    // the encoder is the one of the application, so that a message is escaped as every other
    // answer of the application is.
    public static Task WriteMessageAsync(HttpContext httpContext, int status, string message) =>
        WriteObjectAsync(httpContext, status, "message", message);

    // A write without events has no revision, which the answer says with an empty one.
    public static Task WriteRevisionAsync(HttpContext httpContext, string? revision) =>
        WriteObjectAsync(httpContext, StatusCodes.Status200OK, "revision", revision ?? "");

    private static Task WriteObjectAsync(HttpContext httpContext, int status, string key, string value)
    {
        var serializerOptions = httpContext.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        var body = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(body, new JsonWriterOptions { Encoder = serializerOptions.Encoder }))
        {
            writer.WriteStartObject();
            writer.WriteString(key, value);
            writer.WriteEndObject();
        }

        body.Write("\n"u8);

        return WriteAsync(httpContext, status, body.WrittenMemory);
    }

    // The body is written without the token of the request, since a caller who went away is
    // answered as well, and the server drops what nobody reads.
    private static async Task WriteAsync(HttpContext httpContext, int status, ReadOnlyMemory<byte> body)
    {
        httpContext.Response.StatusCode = status;
        httpContext.Response.ContentType = "application/json";
        httpContext.Response.Headers.CacheControl = "no-store";
        httpContext.Response.ContentLength = body.Length;

        await httpContext.Response.Body.WriteAsync(body).ConfigureAwait(false);
    }
}
