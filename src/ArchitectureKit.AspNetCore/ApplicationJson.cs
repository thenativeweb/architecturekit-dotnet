using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ArchitectureKit.AspNetCore;

// The JSON of the application: the options that ConfigureHttpJsonOptions sets, with their naming
// policy, converters, encoder, and type resolvers, which everything the kit answers with on behalf
// of the application is encoded with, as every other answer of the application is.
internal static class ApplicationJson
{
    public static JsonSerializerOptions OptionsOf(HttpContext httpContext) =>
        httpContext.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;

    // Encodes a value as ASP.NET Core encodes one that a handler returns: by its declared type,
    // unless it has a type derived from that one, which is encoded with all of its fields, while a
    // polymorphic declared type decides itself how to encode the types derived from it. It throws
    // whatever the encoding throws, including for a type that a type resolver does not know.
    public static byte[] Encode<TValue>(HttpContext httpContext, TValue value)
    {
        var serializerOptions = OptionsOf(httpContext);

        var type = typeof(TValue);
        if (value is not null && value.GetType() != type && serializerOptions.GetTypeInfo(type).PolymorphismOptions is null)
        {
            type = value.GetType();
        }

        var encoded = JsonSerializer.SerializeToUtf8Bytes(value, serializerOptions.GetTypeInfo(type));

        // A converter of the application that writes nothing passes the serializer, which checks
        // what a converter writes only inside of a value, but nothing is no JSON, so it is refused
        // as any other value that cannot be encoded.
        if (encoded.Length == 0)
        {
            throw new JsonException($"The value of the type {type} encodes to no JSON, since its converter writes nothing.");
        }

        return encoded;
    }
}
