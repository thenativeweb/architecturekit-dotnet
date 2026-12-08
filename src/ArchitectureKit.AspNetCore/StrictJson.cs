using System;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace ArchitectureKit.AspNetCore;

// Decodes a body strictly, by the JSON options of the application, with the strictness of Go
// enforced on top of them, and says what is wrong with a body that does not fit in words of the
// kit's own. It refuses the failures in the order in which Go does:
//
// 1. Anything that is wrong with the JSON text, wherever it is (see JsonSyntax).
// 2. Two names that differ in case only and fall on the same member (see JsonShape).
// 3. A body of null for a type that does not take it.
// 4. Anything that decoding finds, in the order of the body (see DecodingFailure), together with
//    what decoding does not find, but Go does (see JsonShape).
internal static class StrictJson
{
    // The strict options of every set of options of an application, made once, since options that
    // are used once are expensive: they hold the metadata of every type that they decode.
    private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonSerializerOptions> StrictOptions = [];

    public static TBody Decode<TBody>(byte[] body, JsonSerializerOptions applicationOptions)
    {
        var options = StrictOptions.GetValue(applicationOptions, MakeStrict);
        var typeInfo = (JsonTypeInfo<TBody>)options.GetTypeInfo(typeof(TBody));
        var root = ValueMetadata.Of(options, typeof(TBody));

        // The JSON text is read by the same rules as decoding reads it.
        var readerOptions = new JsonReaderOptions
        {
            MaxDepth = options.MaxDepth,
            CommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
        };

        JsonSyntax.Check(body, readerOptions);
        var foundFailure = JsonShape.Check(body, root, readerOptions);
        RefuseNull(body, root);

        TBody? value;
        try
        {
            value = JsonSerializer.Deserialize(body, typeInfo);
        }
        catch (JsonException exception)
        {
            if (foundFailure is not null && foundFailure.Offset < (JsonPlaces.OffsetOf(body, exception) ?? long.MaxValue))
            {
                throw foundFailure.ToException(body, readerOptions);
            }

            throw DecodingFailure.Describe(exception, body, root, readerOptions);
        }

        // System.Text.Json refuses an object of an abstract polymorphic type without its
        // discriminator with a NotSupportedException, which the shape of the body has found, along
        // with any failure before it. Any other such exception is a programming error, which a body
        // that does not fit is answered with first, as it is with any failure that comes before it.
        catch (NotSupportedException) when (foundFailure is not null)
        {
            throw foundFailure.ToException(body, readerOptions);
        }

        if (foundFailure is not null)
        {
            throw foundFailure.ToException(body, readerOptions);
        }

        // A body of null is refused for every type that does not take it, so null comes back only
        // for a type that does, such as object, whose caller expects it. The compiler cannot tell
        // that from a type parameter without constraints, hence the operator.
        return value!;
    }

    // JSON allows nothing else as whitespace, not even a form feed.
    public static bool IsWhitespace(ReadOnlySpan<byte> text) => text.TrimStart(" \t\r\n"u8).IsEmpty;

    // Refuses a body of null for a type whose kind the kit can tell, and says which kind the body
    // has to be. System.Text.Json takes null for no value at all, so the body would come out as
    // null, or as the default value of a value type, while any other value of the wrong kind is
    // refused. A type whose kind the kit cannot tell, such as object, or one that decodes itself,
    // gets null as any other value, and decides itself what it means.
    private static void RefuseNull(byte[] body, ValueMetadata? root)
    {
        if (!body.AsSpan().Trim(" \t\r\n"u8).SequenceEqual("null"u8) || root?.Kind is not { } kind)
        {
            return;
        }

        throw new MalformedRequestException($"The body must be {kind}.");
    }

    // The names of the members match by the rules of the application, which match them regardless
    // of case by default, as Go does, while everything that would let a body slip through without
    // a word is refused: an unknown member, a name that occurs twice, a number in a string, a
    // comment, a comma too many, null for a value that does not take it, and a missing argument of
    // a constructor without a default value. The members of an object have no order in JSON, and a
    // caller may sort them, as Go does with the keys of a map, so the discriminator of a polymorphic
    // type is taken anywhere in its object, as Rust takes it, rather than only first, which
    // System.Text.Json requires by default, since it has to buffer the object to find it otherwise.
    // The body is buffered as a whole anyway.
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
            AllowOutOfOrderMetadataProperties = true,
        };
        options.MakeReadOnly(populateMissingResolver: true);

        return options;
    }
}
