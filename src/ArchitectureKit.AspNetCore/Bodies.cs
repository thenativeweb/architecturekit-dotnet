using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace ArchitectureKit.AspNetCore;

// Reads the body of a request, as HttpApi.BodyOfAsync describes it.
internal static class Bodies
{
    public static async Task<TBody> OfAsync<TBody>(HttpContext httpContext)
    {
        if (typeof(TBody) == typeof(NoBody))
        {
            await RequireNoBodyAsync(httpContext).ConfigureAwait(false);

            // TBody is NoBody here, which the compiler cannot know, so the value takes the way
            // through object.
            return (TBody)(object)default(NoBody);
        }

        RequireJson(httpContext.Request);

        var body = await ReadAsync(httpContext).ConfigureAwait(false);
        var options = httpContext.RequestServices.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;

        return StrictJson.Decode<TBody>(body, options);
    }

    // Requiring JSON is not pedantry: a form in a browser can only send urlencoded, multipart, or
    // plain text, and only those count as simple requests without a preflight of CORS. Demanding
    // JSON therefore shuts out writes from another origin, whatever the application uses to
    // authenticate. The media type is parsed rather than matched as a substring, since
    // "text/plain; application/json" would pass a substring test, and it has to be exactly
    // application/json, since HasJsonContentType of ASP.NET Core takes any type that ends in +json
    // as well, which Go and Rust do not.
    private static void RequireJson(HttpRequest request)
    {
        var contentType = request.ContentType;
        if (string.IsNullOrEmpty(contentType))
        {
            throw new UnsupportedMediaTypeException("The Content-Type is required.");
        }

        if (!MediaTypeHeaderValue.TryParse(contentType, out var parsed) || parsed.MediaType.Value is not { } mediaType)
        {
            throw new UnsupportedMediaTypeException($"The Content-Type {Quoted.Of(contentType)} could not be parsed.");
        }

        // A media type is case-insensitive, so it is named in lowercase, as Go names it.
        var lowercaseMediaType = mediaType.ToLowerInvariant();
        if (lowercaseMediaType != "application/json")
        {
            throw new UnsupportedMediaTypeException($"The media type {Quoted.Of(lowercaseMediaType)} is not application/json.");
        }
    }

    // A request without a body is refused if a browser sends it from another origin, before its
    // body is looked at. Then the body is read, and accepted only if it is empty, or {}.
    private static async Task RequireNoBodyAsync(HttpContext httpContext)
    {
        if (!IsFromSameOrigin(httpContext.Request))
        {
            throw new ForbiddenException("A request without a body is not accepted from another origin.");
        }

        var body = await ReadAsync(httpContext).ConfigureAwait(false);
        if (body.Length == 0 || IsEmptyObject(body))
        {
            return;
        }

        throw new MalformedRequestException("This route takes no body, so the body has to be empty, or {}.");
    }

    // The rules of Go's http.CrossOriginProtection without trusted origins, which Rust builds the
    // same way, since ASP.NET Core has no counterpart: CORS refuses nothing on the side of the
    // server, and antiforgery works with tokens instead. The host is compared as it is written, as
    // Go and Rust compare it, port included.
    //
    // QUERY passes as well, as it does in Go and Rust, where the kit does not ask
    // http.CrossOriginProtection for it, since that refuses it. A browser sends QUERY from another
    // origin only once CORS allows it, also without a body, since CORS does not deem it safe, and
    // a form cannot send it, so the check would add nothing but keep a browser frontend on another
    // origin from asking a query that takes no body.
    private static bool IsFromSameOrigin(HttpRequest request)
    {
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method) || HttpMethods.Equals(request.Method, HttpMethods.Query))
        {
            return true;
        }

        if (request.Headers.TryGetValue("Sec-Fetch-Site", out var site))
        {
            return site.ToString() is "same-origin" or "none";
        }

        if (!request.Headers.TryGetValue(HeaderNames.Origin, out var originValue))
        {
            return true;
        }

        var origin = originValue.ToString();
        var schemeEnd = origin.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
        {
            return false;
        }

        var rest = origin[(schemeEnd + 3)..];
        var pathStart = rest.IndexOf('/', StringComparison.Ordinal);
        var originHost = pathStart < 0 ? rest : rest[..pathStart];

        return request.Host.HasValue && originHost == request.Host.Value;
    }

    // {} is the object without members, with nothing but whitespace around it and inside it.
    private static bool IsEmptyObject(byte[] body)
    {
        var reader = new Utf8JsonReader(body, new JsonReaderOptions { AllowMultipleValues = true });

        try
        {
            return reader.Read() && reader.TokenType == JsonTokenType.StartObject
                && reader.Read() && reader.TokenType == JsonTokenType.EndObject
                && StrictJson.IsWhitespace(body.AsSpan((int)reader.BytesConsumed));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // Reads at most MaxRequestBody bytes, and tells a body that is too large apart from one that
    // could not be read. A body that the server cuts off at a lower limit of its own is too large
    // as well. The exception of reading is the reader's, such as that of a middleware that
    // decompresses the body, whose text names its own details, so the caller is told that the body
    // could not be read, in words of the kit, while the exception still holds it. A caller who went
    // away is no mistake in the request, so a cancellation passes as it is.
    private static async Task<byte[]> ReadAsync(HttpContext httpContext)
    {
        using var body = new MemoryStream();
        var chunk = new byte[16 * 1024];

        while (true)
        {
            int read;
            try
            {
                read = await httpContext.Request.Body.ReadAsync(chunk, httpContext.RequestAborted).ConfigureAwait(false);
            }
            catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                throw ExceedingTheServer(httpContext, exception);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new MalformedRequestException("The body could not be read.", exception);
            }

            if (read == 0)
            {
                return body.ToArray();
            }

            body.Write(chunk, 0, read);
            if (body.Length > HttpApi.MaxRequestBody)
            {
                throw new RequestTooLargeException(TooLargeText(HttpApi.MaxRequestBody));
            }
        }
    }

    // The limit of the server is the one that the request has while it is read, as Kestrel sets it
    // from its options or from the RequestSizeLimit of the endpoint. Without it, the text cannot
    // name it, so it says what Rust says.
    private static RequestTooLargeException ExceedingTheServer(HttpContext httpContext, BadHttpRequestException exception)
    {
        if (httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize is { } limit)
        {
            return new RequestTooLargeException(TooLargeText(limit), exception);
        }

        return new RequestTooLargeException("The request body exceeds the limit of the server.", exception);
    }

    private static string TooLargeText(long limit) =>
        string.Create(CultureInfo.InvariantCulture, $"The request body is too large, since at most {limit} bytes are read.");
}
