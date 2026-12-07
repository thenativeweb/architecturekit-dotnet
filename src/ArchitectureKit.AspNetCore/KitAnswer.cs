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

    // Answers with JSON that is encoded already, such as the result of a query, together with the
    // revision that it shows and its tag, if there are any.
    public static Task WriteJsonAsync(HttpContext httpContext, ReadOnlyMemory<byte> json, string? revision = null, string? tag = null)
    {
        var body = new ArrayBufferWriter<byte>(json.Length + 1);
        body.Write(json.Span);
        body.Write("\n"u8);

        return WriteAsync(httpContext, StatusCodes.Status200OK, body.WrittenMemory, revision, tag);
    }

    // Answers a caller who holds the answer already, with its revision and its tag, and without a
    // body.
    public static void WriteUnchanged(HttpContext httpContext, string revision, string tag)
    {
        httpContext.Response.StatusCode = StatusCodes.Status304NotModified;
        WriteRevision(httpContext, revision, tag);
    }

    // Answers with an object of the kit, whose members the given function writes, such as the
    // answer of health.
    public static Task WriteObjectAsync(HttpContext httpContext, int status, Action<Utf8JsonWriter> writeMembers)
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

    // An answer without a revision has no tag that a cache could ask about, and it may be the
    // outcome of a command, or hold what only its caller may see. Without a word on caching, HTTP
    // lets a cache keep it for a while that it picks itself, and hand it out again, so it says that
    // no cache may keep it.
    //
    // The body is written without the token of the request, since a caller who went away is
    // answered as well, and the server drops what nobody reads.
    private static async Task WriteAsync(HttpContext httpContext, int status, ReadOnlyMemory<byte> body, string? revision = null, string? tag = null)
    {
        httpContext.Response.StatusCode = status;
        httpContext.Response.ContentType = "application/json";
        httpContext.Response.Headers.CacheControl = "no-store";
        httpContext.Response.ContentLength = body.Length;

        if (!string.IsNullOrEmpty(revision))
        {
            WriteRevision(httpContext, revision, tag);
        }

        await httpContext.Response.Body.WriteAsync(body).ConfigureAwait(false);
    }

    // Without no-cache, a cache is free to decide for itself how long the answer stays good, and it
    // does not ask again until it has. The tag still saves the body when nothing has changed; this
    // only insists that it asks. It replaces no-store, which every answer without a revision carries.
    //
    // Private keeps shared caches, such as proxies, from keeping the answer at all. Whether an answer
    // is the same for everybody is something only the application knows, and even a public one may
    // differ between anonymous callers, so the kit does not guess.
    private static void WriteRevision(HttpContext httpContext, string revision, string? tag)
    {
        httpContext.Response.Headers.CacheControl = "private, no-cache";
        httpContext.Response.Headers[HttpApi.RevisionHeader] = revision;

        if (tag is not null)
        {
            httpContext.Response.Headers.ETag = tag;
        }
    }
}
