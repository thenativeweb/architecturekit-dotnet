using System;
using System.Buffers;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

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
        WriteObjectAsync(httpContext, status, writer => writer.WriteString("message", message));

    // A write without events has no revision, which the answer says with an empty one. The fields
    // that the command adds come after it, in the order of their encoding.
    public static Task WriteRevisionAsync(HttpContext httpContext, string? revision, JsonElement? fields = null) =>
        WriteObjectAsync(httpContext, StatusCodes.Status200OK, writer =>
        {
            writer.WriteString("revision", revision ?? "");

            if (fields is { } addedFields)
            {
                foreach (var field in addedFields.EnumerateObject())
                {
                    field.WriteTo(writer);
                }
            }
        });

    // Answers with JSON that is encoded already, such as the result of a query.
    public static Task WriteJsonAsync(HttpContext httpContext, ReadOnlyMemory<byte> json)
    {
        var body = new ArrayBufferWriter<byte>(json.Length + 1);
        body.Write(json.Span);
        body.Write("\n"u8);

        return WriteAsync(httpContext, StatusCodes.Status200OK, body.WrittenMemory);
    }

    private static Task WriteObjectAsync(HttpContext httpContext, int status, Action<Utf8JsonWriter> writeMembers)
    {
        var serializerOptions = ApplicationJson.OptionsOf(httpContext);
        var body = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(body, new JsonWriterOptions { Encoder = serializerOptions.Encoder }))
        {
            writer.WriteStartObject();
            writeMembers(writer);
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
