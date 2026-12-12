using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization.Metadata;

namespace ArchitectureKit;

// System.Text.Json writes the properties of a type, but neither its fields nor the items of a
// value tuple, so a type that keeps its data in fields, such as a value object with readonly
// fields, and a value tuple would be written as {}, without an error, and a schema derived for
// them would allow nothing else. So the kit refuses them, both when it derives a schema and when
// it writes an event, rather than lose their data silently. Reading is left as it is, so that an
// event that was written as {} before can still be read.
//
// Only a type whose data would be lost is refused: one that is written as an object without a
// single property, while it holds fields of an instance other than those the compiler generates,
// such as the backing fields of auto-properties. A type with properties is written with them, so
// a field next to them is left out, as System.Text.Json leaves it out, and a field that is marked
// with [JsonInclude] is written as a property. A type that a converter writes is not an object to
// the serializer, so it is written as the converter decides.
internal static class UnwrittenData
{
    // Returns why the data of a type is not written, with how to resolve it, or null if it is
    // written.
    public static Refusal? Of(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
        {
            return null;
        }

        var type = typeInfo.Type;

        if (IsValueTuple(type))
        {
            return new Refusal("is a value tuple, whose items are not written", "use a record instead");
        }

        if (typeInfo.Properties.Any(property => property.Get is not null))
        {
            return null;
        }

        var hasFields = type
            .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Any(field => !field.IsDefined(typeof(CompilerGeneratedAttribute)));

        return hasFields
            ? new Refusal("keeps its data in fields, which are not written", "use properties instead, or mark the fields with [JsonInclude]")
            : null;
    }

    private static bool IsValueTuple(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition().FullName?.StartsWith("System.ValueTuple`", StringComparison.Ordinal) == true;

    // The predicate completes a sentence about the type, and the hint says how to resolve it. Both
    // are used for the refusal of a schema, which names the type within a sentence of its own, and
    // for the refusal of writing, which names the type itself.
    public sealed record Refusal(string Predicate, string Hint)
    {
        public string SchemaHint => $"{char.ToUpperInvariant(Hint[0])}{Hint[1..]}.";

        public string WritingText(Type type) => $"The type '{TypeNames.Of(type)}' {Predicate}; {Hint}.";
    }
}
