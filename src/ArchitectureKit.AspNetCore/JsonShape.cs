using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace ArchitectureKit.AspNetCore;

// Reads a body along the metadata of the type that it is decoded into, as far as the kit can tell
// what its values hold, for failures that decoding does not report where Go does:
//
// - Two names of an object that differ in case only and fall on the same member are refused, as a
//   name that occurs twice. Go refuses them before it decodes anything, while System.Text.Json
//   refuses them only once it reaches them, after any earlier value of the wrong kind.
// - A number too large for its type of floating-point numbers is found, which System.Text.Json takes
//   for infinity without a word. It is out of range, as in Go.
// - An item of null is found where the annotations of the member say that its items do not take
//   null, which System.Text.Json does not check. It is of the wrong kind, as in Go.
// - An object of an abstract polymorphic type without its discriminator is found, which
//   System.Text.Json refuses with an exception that is no JsonException. The discriminator is
//   missing, as a required member is.
//
// The latter three are where they are in the body, so the first of them is returned, which decoding
// does not report, unless decoding fails before it.
internal static class JsonShape
{
    public static FoundFailure? Check(byte[] body, ValueMetadata? root, JsonReaderOptions readerOptions)
    {
        var reader = new Utf8JsonReader(body, readerOptions);
        var containers = new Stack<Container>();
        FoundFailure? failure = null;

        // The metadata of the next value, which a name sets for the value after it.
        var next = root;

        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.EndObject:
                    var ending = containers.Pop();

                    // Nothing in such an object can fail before its end, since the kit cannot tell
                    // what its values hold without its discriminator, so the failure is found at
                    // its end, but lies where it starts.
                    if (failure is null && ending.MissingDiscriminator is { } discriminator)
                    {
                        failure = new FoundFailure(ending.Start, $"{Subject.Of([.. NamesOf(containers), discriminator])} is missing.");
                    }

                    continue;
                case JsonTokenType.EndArray:
                    containers.Pop();
                    continue;
                case JsonTokenType.PropertyName:
                    // The reader hands back null for the token null only.
                    var name = reader.GetString() ?? "";
                    next = containers.Peek().Member(name, out var isTwice);
                    if (isTwice)
                    {
                        throw new FoundFailure(reader.TokenStartIndex, $"The field {Quoted.Of(name)} occurs twice.").ToException(body, readerOptions);
                    }

                    continue;
            }

            // The body itself is in no container, which leaves the container null.
            _ = containers.TryPeek(out var container);
            if (container is { IsArray: true })
            {
                next = container.Item();
            }

            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    containers.Push(new Container(next, isArray: false, reader.TokenStartIndex));
                    break;
                case JsonTokenType.StartArray:
                    containers.Push(new Container(next, isArray: true, reader.TokenStartIndex));
                    break;
                case JsonTokenType.Number when failure is null && IsOutOfRange(next, reader.ValueSpan):
                    failure = new FoundFailure(reader.TokenStartIndex, $"{Subject.Of(NamesOf(containers))} is out of range.");
                    break;

                // A member that refuses null is left to decoding, which knows more about members
                // than their annotations, such as a constructor that takes null for them.
                case JsonTokenType.Null when failure is null && container is { HoldsItems: true } && next is { RefusesNull: true }:
                    failure = new FoundFailure(reader.TokenStartIndex, $"{Subject.Of(NamesOf(containers))} must be {next.Kind}.");
                    break;
            }
        }

        return failure;
    }

    private static List<string> NamesOf(Stack<Container> containers) => containers.Reverse().Select(enclosing => enclosing.Segment).ToList();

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
    private sealed class Container(ValueMetadata? value, bool isArray, long start)
    {
        private readonly ValueMetadata? _value = value is { IsReadable: true } ? value : null;

        // The name of the discriminator that an object of an abstract polymorphic type needs, since
        // System.Text.Json cannot create the type itself, or null for any other container. Its name
        // is matched exactly, as System.Text.Json matches it, whatever the application says about
        // the names of members.
        private readonly string? _discriminator =
            !isArray && value is { DecodesItself: false, Type.IsAbstract: true, TypeInfo.PolymorphismOptions: { } polymorphism }
                ? polymorphism.TypeDiscriminatorPropertyName
                : null;

        // The members of the object that names fell on so far.
        private readonly HashSet<JsonPropertyInfo> _members = [];

        private int _index = -1;

        private bool _hasDiscriminator;

        public bool IsArray { get; } = isArray;

        // Where the container starts in the body.
        public long Start { get; } = start;

        // The name of the discriminator that the object needs, if it has none.
        public string? MissingDiscriminator => _hasDiscriminator ? null : _discriminator;

        // Whether the values in the container are items of a list or values of a dictionary, rather
        // than members of an object.
        public bool HoldsItems => _value?.TypeInfo.Kind is JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary;

        // The name of the current member, or the index of the current item.
        public string Segment { get; private set; } = "";

        // Returns the metadata of the value of the member that the name falls on, and tells
        // whether an earlier name of the object fell on it already.
        public ValueMetadata? Member(string name, out bool isTwice)
        {
            isTwice = false;
            Segment = name;
            _hasDiscriminator |= name == _discriminator;

            // The keys of a dictionary are different names, even if they differ in case only, as
            // are the names of an object whose members the kit cannot tell.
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

                    isTwice = !_members.Add(property);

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
