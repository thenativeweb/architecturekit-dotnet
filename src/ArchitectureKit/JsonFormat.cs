using System;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace ArchitectureKit;

// The kit writes and reads the data of events with options of its own, rather than with those of
// the client, since the schemas it derives describe what exactly these options write. A schema
// cannot be changed once it is registered, so these options cannot be changed either, neither
// by the application nor by the kit without breaking the schemas registered so far.
internal static class JsonFormat
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            // Property names in camelCase are what JSON usually looks like, and what the client of
            // EventSourcingDB uses by default as well. The keys of a dictionary are data rather
            // than names, so they stay as they are.
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,

            // Writing null rather than leaving a property out keeps every property that is not
            // marked as optional required in the schema, so that the database can tell a missing
            // property from one without a value.
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,

            // Reading follows the Go port: the case of a property name does not matter, an unknown
            // property is skipped, and a missing one keeps its default value, so that an older
            // event can still be read after a property was added. The Rust port differs, since
            // serde matches names exactly, and fails on a missing field unless it is an Option or
            // has a default.
            PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,

            NumberHandling = JsonNumberHandling.Strict,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver
            {
                Modifiers = { RefuseWritingUnwrittenData },
            },
        };

        options.Converters.Add(new EnumConverterFactory());
        options.MakeReadOnly();

        return options;
    }

    // A type whose data would not be written is refused once a value of it is written, wherever
    // it is within the data of an event, while it is still read (see UnwrittenData). The serializer
    // creates the contract of a type once, so the type is checked once, and refusing it changes
    // neither what is written nor the schema of anything else.
    private static void RefuseWritingUnwrittenData(JsonTypeInfo typeInfo)
    {
        if (UnwrittenData.Of(typeInfo) is { } unwritten)
        {
            var text = unwritten.WritingText(typeInfo.Type);
            typeInfo.OnSerializing = _ => throw new InvalidOperationException(text);
        }
    }

    // An enum is written as the camelCase text of its name, since a number says nothing once the
    // members of the enum are reordered, and a stored event cannot be changed afterwards.
    //
    // A converter in the options takes precedence over a [JsonConverter] attribute on a type, so
    // this factory leaves out an enum that has a converter of its own, such as
    // JsonNumberEnumConverter, which would otherwise be ignored without notice.
    private sealed class EnumConverterFactory : JsonConverterFactory
    {
        // Integer values are not allowed, so that a value without a name, such as (Status)42, is
        // refused when it is written, rather than being written as a number that the schema
        // does not allow.
        private readonly JsonStringEnumConverter _converter = new(JsonNamingPolicy.CamelCase, allowIntegerValues: false);

        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsEnum && typeToConvert.GetCustomAttribute<JsonConverterAttribute>() is null;

        public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            _converter.CreateConverter(typeToConvert, options);
    }
}
