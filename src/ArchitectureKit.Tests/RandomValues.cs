using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArchitectureKit.Tests;

// Creates random values of the types the schema derivation describes, so that the database can
// check that it accepts whatever the kit writes for them. A value is null only where its type is
// declared as nullable, since that is what the schema allows, collections are sometimes empty,
// and the depth is limited. The values come from a fixed seed, so that a failure can be repeated.
public sealed class RandomValues(int seed)
{
    private const int MaximumDepth = 3;

    // Text elements rather than characters, so that the emoji is never split into a lone half of
    // a surrogate pair.
    private static readonly string[] _textElements =
    [
        "a", "b", "c", "X", "Y", "Z", "0", "1", "9", " ", "\"", "\\", "/", "\n", "\t", "\u0000", "\u001f",
        "é", "ü", "ß", "€", "\U0001F600", "<", ">", "&", "'",
    ];

    private readonly Random _random = new(seed);

    private readonly NullabilityInfoContext _nullabilityContext = new();

    public T Create<T>() where T : new() => (T)CreateObject(typeof(T), depth: 0);

    private object? Create(Type type, NullabilityInfo? nullability, int depth)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlyingType)
        {
            return IsNull(depth) ? null : CreateValue(underlyingType, nullability?.GenericTypeArguments.FirstOrDefault(), depth);
        }

        if (!type.IsValueType && nullability?.ReadState != NullabilityState.NotNull && IsNull(depth))
        {
            return null;
        }

        return CreateValue(type, nullability, depth);
    }

    private bool IsNull(int depth) => depth > MaximumDepth || _random.Next(3) == 0;

    private object CreateValue(Type type, NullabilityInfo? nullability, int depth) => type switch
    {
        _ when type == typeof(bool) => _random.Next(2) == 1,
        _ when type == typeof(sbyte) => (sbyte)_random.Next(sbyte.MinValue, sbyte.MaxValue + 1),
        _ when type == typeof(byte) => (byte)_random.Next(byte.MinValue, byte.MaxValue + 1),
        _ when type == typeof(short) => (short)_random.Next(short.MinValue, short.MaxValue + 1),
        _ when type == typeof(ushort) => (ushort)_random.Next(ushort.MinValue, ushort.MaxValue + 1),
        _ when type == typeof(int) => (int)NextUInt64(),
        _ when type == typeof(uint) => (uint)NextUInt64(),
        _ when type == typeof(long) => (long)NextUInt64(),
        _ when type == typeof(ulong) => NextUInt64(),
        _ when type == typeof(float) => (float)NextDouble(float.MaxValue),
        _ when type == typeof(double) => NextDouble(double.MaxValue),
        _ when type == typeof(decimal) => new decimal(_random.Next(), _random.Next(), _random.Next(), _random.Next(2) == 1, (byte)_random.Next(29)),
        _ when type == typeof(string) => NextText(),
        _ when type == typeof(char) => NextCharacter(),
        _ when type == typeof(DateTimeOffset) => NextInstant(),
        _ when type == typeof(Guid) => new Guid(NextBytes(16)),
        _ when type == typeof(DateOnly) => DateOnly.FromDayNumber(_random.Next(DateOnly.MaxValue.DayNumber + 1)),
        _ when type == typeof(TimeOnly) => new TimeOnly(_random.NextInt64(TimeOnly.MaxValue.Ticks + 1)),
        _ when type == typeof(TimeSpan) => new TimeSpan((long)NextUInt64()),
        _ when type == typeof(Uri) => _random.Next(2) == 0
            ? new Uri($"https://example.com/{_random.Next()}")
            : new Uri($"books/{_random.Next()}", UriKind.Relative),
        _ when type == typeof(byte[]) => NextBytes(_random.Next(8)),
        _ when type == typeof(object) => NextJson(depth, isNullAllowed: false) ?? false,
        _ when type == typeof(JsonElement) => JsonSerializer.SerializeToElement(NextJson(depth, isNullAllowed: true)),
        _ when type == typeof(System.Text.Json.Nodes.JsonNode) =>
            JsonSerializer.SerializeToNode(NextJson(depth, isNullAllowed: false)) ?? new System.Text.Json.Nodes.JsonObject(),
        { IsEnum: true } => NextEnumValue(type),
        { IsArray: true } => CreateArray(type, nullability, depth),
        _ when GetDictionaryTypes(type) is (Type keyType, Type valueType) => CreateDictionary(keyType, valueType, nullability, depth),
        _ when GetElementType(type) is { } elementType => CreateCollection(type, elementType, nullability, depth),
        _ => CreateObject(type, depth),
    };

    private object CreateObject(Type type, int depth)
    {
        var instance = Activator.CreateInstance(type) ??
            throw new InvalidOperationException($"No value of the type '{type}' can be created.");

        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (property.SetMethod is null || property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            property.SetValue(instance, Create(property.PropertyType, _nullabilityContext.Create(property), depth + 1));
        }

        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public))
        {
            if (field.GetCustomAttribute<JsonIncludeAttribute>() is not null)
            {
                field.SetValue(instance, Create(field.FieldType, _nullabilityContext.Create(field), depth + 1));
            }
        }

        return instance;
    }

    private Array CreateArray(Type type, NullabilityInfo? nullability, int depth)
    {
        var elementType = type.GetElementType() ?? typeof(object);
        var elements = CreateElements(elementType, nullability?.ElementType, depth);
        var array = Array.CreateInstance(elementType, elements.Count);

        for (var index = 0; index < elements.Count; index++)
        {
            array.SetValue(elements[index], index);
        }

        return array;
    }

    private object CreateCollection(Type type, Type elementType, NullabilityInfo? nullability, int depth)
    {
        var list = (IList)(Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType)) ??
            throw new InvalidOperationException($"No list of the type '{elementType}' can be created."));

        foreach (var element in CreateElements(elementType, nullability?.GenericTypeArguments.FirstOrDefault(), depth))
        {
            list.Add(element);
        }

        if (type.IsAssignableFrom(list.GetType()))
        {
            return list;
        }

        // A set, or another collection that can be created from the elements.
        return Activator.CreateInstance(type, list) ??
            throw new InvalidOperationException($"No collection of the type '{type}' can be created.");
    }

    private List<object?> CreateElements(Type elementType, NullabilityInfo? elementNullability, int depth)
    {
        var count = depth > MaximumDepth ? 0 : _random.Next(4);

        return [.. Enumerable.Range(0, count).Select(_ => Create(elementType, elementNullability, depth + 1))];
    }

    private IDictionary CreateDictionary(Type keyType, Type valueType, NullabilityInfo? nullability, int depth)
    {
        var dictionary = (IDictionary)(Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(keyType, valueType)) ??
            throw new InvalidOperationException($"No dictionary of the types '{keyType}' and '{valueType}' can be created."));
        var count = depth > MaximumDepth ? 0 : _random.Next(4);
        var valueNullability = nullability?.GenericTypeArguments.Length == 2 ? nullability.GenericTypeArguments[1] : null;

        for (var index = 0; index < count; index++)
        {
            var key = CreateValue(keyType, nullability: null, depth + 1);

            if (!dictionary.Contains(key))
            {
                dictionary.Add(key, Create(valueType, valueNullability, depth + 1));
            }
        }

        return dictionary;
    }

    private static (Type KeyType, Type ValueType)? GetDictionaryTypes(Type type)
    {
        if (!type.IsGenericType)
        {
            return null;
        }

        var definition = type.GetGenericTypeDefinition();
        var isDictionary = definition == typeof(Dictionary<,>) || definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>);

        return isDictionary ? (type.GetGenericArguments()[0], type.GetGenericArguments()[1]) : null;
    }

    private static Type? GetElementType(Type type) =>
        type.IsGenericType && type.GetGenericArguments().Length == 1 && typeof(IEnumerable).IsAssignableFrom(type)
            ? type.GetGenericArguments()[0]
            : null;

    private ulong NextUInt64() => BitConverter.ToUInt64(NextBytes(8));

    private byte[] NextBytes(int count)
    {
        var bytes = new byte[count];
        _random.NextBytes(bytes);

        return bytes;
    }

    private double NextDouble(double limit) => _random.Next(4) switch
    {
        0 => 0,
        1 => _random.Next(2000) - 1000,
        2 => ((_random.NextDouble() * 2) - 1) * limit,
        _ => ((_random.NextDouble() * 2) - 1) * Math.Pow(10, _random.Next(40) - 20),
    };

    private string NextText() =>
        string.Concat(Enumerable.Range(0, _random.Next(12)).Select(_ => _textElements[_random.Next(_textElements.Length)]));

    private char NextCharacter()
    {
        var characters = _textElements.Where(element => element.Length == 1).ToArray();

        return characters[_random.Next(characters.Length)][0];
    }

    // A day of margin on either side keeps the local time within the range of a DateTime for every
    // offset.
    private DateTimeOffset NextInstant()
    {
        var ticks = _random.NextInt64(DateTime.MinValue.Ticks + TimeSpan.TicksPerDay, DateTime.MaxValue.Ticks - TimeSpan.TicksPerDay);
        var offset = _random.Next(2) == 0 ? TimeSpan.Zero : TimeSpan.FromHours(_random.Next(-14, 15));

        return new DateTimeOffset(new DateTime(ticks, DateTimeKind.Utc)).ToOffset(offset);
    }

    private object NextEnumValue(Type type)
    {
        var values = Enum.GetValuesAsUnderlyingType(type).Cast<object>().Select(Convert.ToInt64).ToArray();

        if (type.GetCustomAttribute<FlagsAttribute>() is null)
        {
            return Enum.ToObject(type, values[_random.Next(values.Length)]);
        }

        var combined = values.Where(_ => _random.Next(2) == 0).Aggregate(0L, (all, value) => all | value);

        return Enum.ToObject(type, combined);
    }

    // A random value of the kinds JSON knows, as the serializer writes them for an object.
    private object? NextJson(int depth, bool isNullAllowed) => _random.Next(6) switch
    {
        0 when isNullAllowed => null,
        0 or 1 => _random.Next(2) == 1,
        2 => NextDouble(double.MaxValue),
        3 => NextText(),
        4 when depth < MaximumDepth => Enumerable.Range(0, _random.Next(3)).Select(_ => NextJson(depth + 1, isNullAllowed: true)).ToList(),
        5 when depth < MaximumDepth => Enumerable.Range(0, _random.Next(3))
            .Select(_ => NextText())
            .Distinct()
            .ToDictionary(key => key, _ => NextJson(depth + 1, isNullAllowed: true)),
        _ => NextText(),
    };
}
