using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace ArchitectureKit.AspNetCore;

// Reads a body along the metadata of the type that it is decoded into, as far as the kit can tell
// what its values hold, for two failures that decoding does not report where Go does:
//
// - Two names of an object that differ in case only and fall on the same member are refused, as a
//   name that occurs twice. Go refuses them before it decodes anything, while System.Text.Json
//   refuses them only once it reaches them, after any earlier value of the wrong kind.
// - A number too large for its type of floating-point numbers is found, which System.Text.Json takes
//   for infinity without a word. It is out of range, as in Go, unless decoding fails before it.
internal static class JsonShape
{
    public static NumberOutOfRange? Check(byte[] body, ValueMetadata? root, JsonReaderOptions readerOptions)
    {
        var reader = new Utf8JsonReader(body, readerOptions);
        var containers = new Stack<Container>();
        NumberOutOfRange? outOfRange = null;

        // The metadata of the next value, which a name sets for the value after it.
        var next = root;

        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.EndObject:
                case JsonTokenType.EndArray:
                    containers.Pop();
                    continue;
                case JsonTokenType.PropertyName:
                    // The reader hands back null for the token null only.
                    next = containers.Peek().Member(reader.GetString() ?? "");
                    continue;
            }

            if (containers.TryPeek(out var container) && container.IsArray)
            {
                next = container.Item();
            }

            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    containers.Push(new Container(next, isArray: false));
                    break;
                case JsonTokenType.StartArray:
                    containers.Push(new Container(next, isArray: true));
                    break;
                case JsonTokenType.Number when outOfRange is null && IsOutOfRange(next, reader.ValueSpan):
                    var names = containers.Reverse().Select(enclosing => enclosing.Segment).ToList();
                    outOfRange = new NumberOutOfRange(reader.TokenStartIndex, names);
                    break;
            }
        }

        return outOfRange;
    }

    private static bool IsOutOfRange(ValueMetadata? value, ReadOnlySpan<byte> number)
    {
        if (value is not { IsReadable: true })
        {
            return false;
        }

        return value.Type switch
        {
            _ when value.Type == typeof(double) => !double.IsFinite(double.Parse(number, NumberStyles.Float, CultureInfo.InvariantCulture)),
            _ when value.Type == typeof(float) => !float.IsFinite(float.Parse(number, NumberStyles.Float, CultureInfo.InvariantCulture)),
            _ when value.Type == typeof(Half) => !Half.IsFinite(Half.Parse(number, NumberStyles.Float, CultureInfo.InvariantCulture)),
            _ => false,
        };
    }

    // An object or a list in the body, with the metadata that it is decoded with, if the kit can
    // tell what it holds.
    private sealed class Container(ValueMetadata? value, bool isArray)
    {
        private readonly ValueMetadata? _value = value is { IsReadable: true } ? value : null;

        // The members of the object that names fell on so far.
        private readonly HashSet<JsonPropertyInfo> _members = [];

        private int _index = -1;

        public bool IsArray { get; } = isArray;

        // The name of the current member, or the index of the current item.
        public string Segment { get; private set; } = "";

        public ValueMetadata? Member(string name)
        {
            Segment = name;

            // The keys of a dictionary are different names, even if they differ in case only, as
            // are the names of an object whose members the kit can not tell.
            switch (_value?.TypeInfo.Kind)
            {
                case JsonTypeInfoKind.Dictionary:
                    return _value.Item;
                case JsonTypeInfoKind.Object:
                    var property = _value.PropertyNamed(name);
                    if (property is null)
                    {
                        return null;
                    }

                    if (!_members.Add(property))
                    {
                        throw new MalformedRequestException($"The field {Quoted.Of(name)} occurs twice.");
                    }

                    return _value.Member(property);
                default:
                    return null;
            }
        }

        public ValueMetadata? Item()
        {
            _index++;
            Segment = _index.ToString(CultureInfo.InvariantCulture);

            return _value?.TypeInfo.Kind == JsonTypeInfoKind.Enumerable ? _value.Item : null;
        }
    }
}

// A number too large for its type of floating-point numbers, where it starts in the body, and the
// names in its path.
internal sealed record NumberOutOfRange(long Offset, IReadOnlyList<string> Names)
{
    public MalformedRequestException ToException() => new(Subject.Sentence($"{Subject.Of(Names)} is out of range."));
}
