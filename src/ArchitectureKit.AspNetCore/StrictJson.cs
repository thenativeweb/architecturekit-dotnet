using System;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArchitectureKit.AspNetCore;

// Decodes a body strictly, by the JSON options of the application, with the strictness of Go
// enforced on top of them.
internal static class StrictJson
{
    // The strict options of every set of options of an application, made once, since options that
    // are used once are expensive: they hold the metadata of every type that they decode.
    private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonSerializerOptions> StrictOptions = [];

    public static TBody Decode<TBody>(byte[] body, JsonSerializerOptions applicationOptions)
    {
        var options = StrictOptions.GetValue(applicationOptions, MakeStrict);

        try
        {
            // A body of null is refused for every type that does not take it, so null comes back
            // only for a type that does, such as object, whose caller expects it. The compiler
            // cannot tell that from a type parameter without constraints, hence the operator.
            return JsonSerializer.Deserialize<TBody>(body, options)!;
        }
        catch (JsonException exception)
        {
            throw new MalformedRequestException("The body cannot be decoded.", exception);
        }
    }

    // JSON allows nothing else as whitespace, not even a form feed.
    public static bool IsWhitespace(ReadOnlySpan<byte> text) => text.TrimStart(" \t\r\n"u8).IsEmpty;

    // The names of the members match by the rules of the application, which match them regardless
    // of case by default, as Go does, while everything that would let a body slip through without
    // a word is refused: an unknown member, a name that occurs twice, a number in a string, a
    // comment, a comma too many, null for a value that does not take it, and a missing argument of
    // a constructor without a default value.
    private static JsonSerializerOptions MakeStrict(JsonSerializerOptions applicationOptions)
    {
        var options = new JsonSerializerOptions(applicationOptions)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            AllowDuplicateProperties = false,
            NumberHandling = JsonNumberHandling.Strict,
            ReadCommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
        };
        options.MakeReadOnly(populateMissingResolver: true);

        return options;
    }
}
