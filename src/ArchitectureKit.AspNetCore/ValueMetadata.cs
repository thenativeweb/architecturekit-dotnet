using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace ArchitectureKit.AspNetCore;

// What the metadata of System.Text.Json tells about a value: the type that it is decoded into, and
// the converter that reads it, which is that of its member, if the member has one of its own, and
// else that of its type. From both follow the kind of JSON value that it takes, and the members that
// its names fall on.
internal sealed record ValueMetadata(JsonTypeInfo TypeInfo, JsonConverter Converter)
{
    public const string KindString = "a string";
    public const string KindNumber = "a number";
    public const string KindBoolean = "a boolean";
    public const string KindArray = "an array";
    public const string KindObject = "an object";

    // The types that System.Text.Json reads from a string, an array of bytes in base64.
    private static readonly HashSet<Type> StringTypes =
    [
        typeof(string), typeof(char), typeof(Guid), typeof(DateTime), typeof(DateTimeOffset),
        typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan), typeof(Uri), typeof(Version), typeof(byte[]),
    ];

    private static readonly HashSet<Type> FloatingPointTypes = [typeof(Half), typeof(float), typeof(double), typeof(decimal)];

    // Returns the metadata of a value of the type, or of the type that a nullable value type holds,
    // since null is a value of no kind of its own. It returns null if the resolver of the application
    // has none, as a context of the source generator has none for a type that it does not know.
    public static ValueMetadata? Of(JsonSerializerOptions options, Type type, JsonConverter? memberConverter = null)
    {
        if (!options.TryGetTypeInfo(Nullable.GetUnderlyingType(type) ?? type, out var typeInfo))
        {
            return null;
        }

        return new ValueMetadata(typeInfo, memberConverter ?? typeInfo.Converter);
    }

    public Type Type => TypeInfo.Type;

    // A converter of System.Text.Json reads a value by rules that the kit knows, while any other one
    // is the application's own, which decides itself what it takes, as a type that decodes itself
    // does in Go.
    public bool DecodesItself => Converter.GetType().Assembly != typeof(JsonSerializer).Assembly;

    // The kit can tell what a value holds unless it decodes itself, or its type is polymorphic,
    // whose members depend on its discriminator.
    public bool IsReadable => !DecodesItself && TypeInfo.PolymorphismOptions is null;

    // Returns the member that System.Text.Json decodes a member of the given name into: the one with
    // that name, or else, if the application matches names regardless of case, one whose name
    // differs in case only.
    public JsonPropertyInfo? PropertyNamed(string name)
    {
        JsonPropertyInfo? namesake = null;

        foreach (var property in TypeInfo.Properties)
        {
            if (property.IsExtensionData)
            {
                continue;
            }

            if (property.Name == name)
            {
                return property;
            }

            if (namesake is null && TypeInfo.Options.PropertyNameCaseInsensitive && string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                namesake = property;
            }
        }

        return namesake;
    }

    public ValueMetadata? Member(JsonPropertyInfo property) => Of(TypeInfo.Options, property.PropertyType, property.CustomConverter);

    // The metadata of an item of a list, or of a value of a dictionary.
    public ValueMetadata? Item => TypeInfo.ElementType is { } elementType ? Of(TypeInfo.Options, elementType) : null;

    public ValueMetadata? Key => TypeInfo.KeyType is { } keyType ? Of(TypeInfo.Options, keyType) : null;

    // Returns the kind of JSON value that the value takes, or null if the kit can not tell, such as
    // for a value that decodes itself, or for object and JsonElement, which take any kind.
    public string? Kind
    {
        get
        {
            if (DecodesItself)
            {
                return null;
            }

            if (Type.IsEnum)
            {
                return EnumNames is null ? KindNumber : KindString;
            }

            if (IsNumber(Type))
            {
                return KindNumber;
            }

            if (Type == typeof(bool))
            {
                return KindBoolean;
            }

            if (StringTypes.Contains(Type))
            {
                return KindString;
            }

            return TypeInfo.Kind switch
            {
                JsonTypeInfoKind.Object or JsonTypeInfoKind.Dictionary => KindObject,
                JsonTypeInfoKind.Enumerable => KindArray,
                _ => null,
            };
        }
    }

    // Returns the names that the converter of an enum writes for its values, or null if it writes
    // their numbers, as System.Text.Json does without a converter for strings. The names are those
    // that the converter writes, so they follow the naming policy of the application.
    public IReadOnlyList<string>? EnumNames
    {
        get
        {
            // A converter of the member is no converter of the type, so the value is written with
            // options that hold it in front of all others.
            var writing = TypeInfo;
            if (Converter != TypeInfo.Converter)
            {
                var options = new JsonSerializerOptions(TypeInfo.Options);
                options.Converters.Insert(0, Converter);
                writing = options.GetTypeInfo(Type);
            }

            var names = new List<string>();
            foreach (var value in Enum.GetValuesAsUnderlyingType(Type))
            {
                var written = JsonSerializer.SerializeToElement(Enum.ToObject(Type, value), writing);
                if (written.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                names.Add(written.GetString() ?? "");
            }

            return names.Count == 0 ? null : names.Distinct().ToList();
        }
    }

    public static bool IsNumber(Type type) => IntegerRangeOf(type) is not null || FloatingPointTypes.Contains(type);

    public static bool IsTime(Type type) => type == typeof(DateTimeOffset) || type == typeof(DateTime);

    // Returns the number of bits of a type of integers, and whether it is signed, or null for any
    // other type.
    public static (int Bits, bool IsSigned)? IntegerRangeOf(Type type)
    {
        return type switch
        {
            _ when type == typeof(sbyte) => (8, true),
            _ when type == typeof(byte) => (8, false),
            _ when type == typeof(short) => (16, true),
            _ when type == typeof(ushort) => (16, false),
            _ when type == typeof(int) => (32, true),
            _ when type == typeof(uint) => (32, false),
            _ when type == typeof(long) => (64, true),
            _ when type == typeof(ulong) => (64, false),
            _ when type == typeof(Int128) => (128, true),
            _ when type == typeof(UInt128) => (128, false),
            _ => null,
        };
    }
}
