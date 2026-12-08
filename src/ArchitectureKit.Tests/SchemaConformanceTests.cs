using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

// The other side of the schema derivation: whatever the kit writes for a value, the database
// accepts under the schema derived for its type, and what the kit never writes, it refuses.
public class SchemaConformanceTests(DatabaseFixture database)
{
    private const string Source = "https://test.architecturekit.io";

    private const int Seed = 1;

    private const int RandomValueCount = 100;

    [Fact]
    public Task AcceptsWhatTheKitWritesForScalars() => ConformsAsync<ConformScalars>("scalars");

    [Fact]
    public Task AcceptsWhatTheKitWritesForContainers() => ConformsAsync<ConformContainers>("containers");

    [Fact]
    public Task AcceptsWhatTheKitWritesForNullableValues() => ConformsAsync<ConformNullables>("nullables");

    [Fact]
    public Task AcceptsWhatTheKitWritesForOptions() => ConformsAsync<ConformOptions>("options");

    [Fact]
    public Task AcceptsWhatTheKitWritesForInheritance() => ConformsAsync<ConformInheritance>("inheritance");

    [Fact]
    public Task AcceptsWhatTheKitWritesForSpecialTypes() => ConformsAsync<ConformSpecial>("special");

    [Fact]
    public Task AcceptsWhatTheKitWritesForAnyValues() => ConformsAsync<ConformAnyValues>("any");

    [Fact]
    public async Task RefusesWhatTheKitDoesNotWrite()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var eventType = await RegisterDerivedAsync<ConformNested>("refuse");
        var subject = UniqueNames.Subject("refuse");

        Task WriteAsync(string data) => database.Client.WriteEventsAsync(
            [new EventCandidate(Source, subject, eventType, JsonDocument.Parse(data).RootElement)],
            token: cancellationToken);

        await WriteAsync("""{"name": "a", "count": null}""");
        await Assert.ThrowsAsync<DbApiException>(() => WriteAsync("""{"name": "a"}"""));
        await Assert.ThrowsAsync<DbApiException>(() => WriteAsync("""{"name": "a", "count": null, "other": 1}"""));
        await Assert.ThrowsAsync<DbApiException>(() => WriteAsync("""{"name": 1, "count": null}"""));
    }

    // The database checks only that a schema is not too strict, so these check, without the
    // database, that it is not too lax either.
    [Fact]
    public void AgreesWithTheSerializerOnNamesAndOptions() => AgreesWithTheSerializer<ConformOptions>();

    [Fact]
    public void AgreesWithTheSerializerOnNullableValues() => AgreesWithTheSerializer<ConformNullables>();

    [Fact]
    public void AgreesWithTheSerializerOnAPropertyThatHidesOneOfABaseClass() => AgreesWithTheSerializer<ConformInheritance>();

    // Checks the derived schema of a type against what the serializer writes, as the Go port does:
    // the properties written for the default value have to be the required ones, the properties
    // written for a filled value have to be all properties, and a property written as null for the
    // default value has to allow null.
    private static void AgreesWithTheSerializer<T>() where T : new()
    {
        var schema = Schemas.Derive<T>();
        var properties = schema["properties"]!.AsObject();
        var written = Written(new T());

        Assert.Equal(
            written.Select(property => property.Key).Order(StringComparer.Ordinal),
            (schema["required"]?.AsArray() ?? []).Select(name => name!.GetValue<string>()).Order(StringComparer.Ordinal));
        Assert.Equal(
            Written(Filled(typeof(T))!).Select(property => property.Key).Order(StringComparer.Ordinal),
            properties.Select(property => property.Key).Order(StringComparer.Ordinal));

        foreach (var (name, _) in written.Where(property => property.Value is null))
        {
            Assert.True(
                properties[name]!.ToJsonString().Contains("""{"type":"null"}""", StringComparison.Ordinal),
                $"The property '{name}' is written as null, so it has to allow null.");
        }
    }

    private static JsonObject Written(object value) => JsonSerializer.SerializeToNode(value, value.GetType(), JsonFormat.Options)!.AsObject();

    // Builds a value of the type whose every property that can be set holds a value that is not
    // empty, so that the serializer writes every property it can write.
    private static object? Filled(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlyingType)
        {
            return Filled(underlyingType);
        }

        if (type == typeof(string))
        {
            return "x";
        }

        if (type == typeof(bool))
        {
            return true;
        }

        if (type == typeof(DateTimeOffset))
        {
            return new DateTimeOffset(2026, 9, 30, 12, 0, 0, TimeSpan.Zero);
        }

        if (type.IsEnum)
        {
            var values = Enum.GetValues(type);

            return values.GetValue(values.Length - 1);
        }

        if (type.IsPrimitive || type == typeof(decimal))
        {
            return Convert.ChangeType(1, type, CultureInfo.InvariantCulture);
        }

        if (type.IsArray)
        {
            var array = Array.CreateInstance(type.GetElementType()!, 1);
            array.SetValue(Filled(type.GetElementType()!), 0);

            return array;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
        {
            var list = (IList)Activator.CreateInstance(type)!;
            list.Add(Filled(type.GetGenericArguments()[0]));

            return list;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            var dictionary = (IDictionary)Activator.CreateInstance(type)!;
            dictionary.Add(Filled(type.GetGenericArguments()[0])!, Filled(type.GetGenericArguments()[1]));

            return dictionary;
        }

        // A struct is boxed, so that setting its properties changes the value that is returned.
        var value = Activator.CreateInstance(type, nonPublic: true)!;
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.CanWrite))
        {
            property.SetValue(value, Filled(property.PropertyType));
        }

        return value;
    }

    // Writes the default value and a hundred random values of the type, and wants the database to
    // accept every one of them under the schema derived for the type.
    private async Task ConformsAsync<T>(string name) where T : new()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var eventType = await RegisterDerivedAsync<T>(name);
        var subject = UniqueNames.Subject(name);
        var randomValues = new RandomValues(Seed);

        var values = new List<T> { new() };
        values.AddRange(Enumerable.Range(0, RandomValueCount).Select(_ => randomValues.Create<T>()));

        var candidates = values
            .Select(value => new EventCandidate(Source, subject, eventType, JsonSerializer.SerializeToElement(value, JsonFormat.Options)))
            .ToList();

        // All of them go in one write, so that the test stays fast. Only if that fails are they
        // written one by one, to name the value that was refused.
        try
        {
            await database.Client.WriteEventsAsync(candidates, token: cancellationToken);

            return;
        }
        catch (DbApiException)
        {
        }

        for (var index = 0; index < candidates.Count; index++)
        {
            try
            {
                await database.Client.WriteEventsAsync([candidates[index]], token: cancellationToken);
            }
            catch (DbApiException exception)
            {
                Assert.Fail($"The database refused value {index}: {candidates[index].Data}: {exception.Message}");
            }
        }
    }

    // Registers the derived schema of a type under an event type of its own, since a registered
    // schema can never change.
    private async Task<string> RegisterDerivedAsync<T>(string name)
    {
        var eventType = UniqueNames.EventType($"conform-{name}");

        await database.Client.RegisterEventSchemaAsync(
            eventType,
            JsonSerializer.SerializeToElement<JsonNode>(Schemas.Derive<T>()),
            TestContext.Current.CancellationToken);

        return eventType;
    }

    private sealed class ConformScalars
    {
        public bool Flag { get; init; }

        public sbyte Tiny { get; init; }

        public byte UnsignedTiny { get; init; }

        public short Small { get; init; }

        public ushort UnsignedSmall { get; init; }

        public int Medium { get; init; }

        public uint UnsignedMedium { get; init; }

        public long Big { get; init; }

        public ulong UnsignedBig { get; init; }

        public float Ratio { get; init; }

        public double Amount { get; init; }

        public decimal Price { get; init; }

        public string Text { get; init; } = "";

        public char Letter { get; init; }
    }

    private sealed class ConformNested
    {
        public string Name { get; init; } = "";

        public int? Count { get; init; }
    }

    private sealed class ConformContainers
    {
        public List<string> Strings { get; init; } = [];

        public int[] Numbers { get; init; } = [];

        public List<List<string>> Matrix { get; init; } = [];

        public HashSet<string> Unique { get; init; } = [];

        public IReadOnlyList<long> ReadOnly { get; init; } = [];

        public Dictionary<string, int> ByName { get; init; } = [];

        public Dictionary<int, string> ByNumber { get; init; } = [];

        public Dictionary<byte, bool> BySmall { get; init; } = [];

        public Dictionary<Guid, string?> ByIdentifier { get; init; } = [];

        public Dictionary<string, List<double>> Lists { get; init; } = [];

        public List<ConformNested> Nested { get; init; } = [];

        public List<int?> NullableNumbers { get; init; } = [];

        public List<string?> NullableStrings { get; init; } = [];

        public List<string>? Maybe { get; init; }

        public byte[] Bytes { get; init; } = [];

        public List<ConformPosition> Positions { get; init; } = [];
    }

    private sealed class ConformNullables
    {
        public int? Number { get; init; }

        public string? Text { get; init; }

        public ConformNested? Nested { get; init; }

        public DateTimeOffset? At { get; init; }

        public decimal? Price { get; init; }

        public ConformPosition? Position { get; init; }

        public ConformStatus? Status { get; init; }

        public byte[]? Bytes { get; init; }

        public Dictionary<string, int>? Counts { get; init; }
    }

    private sealed class ConformOptions
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? OmitText { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int OmitNumber { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? OmitList { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, bool>? OmitDictionary { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public DateTimeOffset OmitAt { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public ConformNested? OmitNested { get; init; }

        [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
        public int QuotedNumber { get; init; }

        [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
        public double QuotedRatio { get; init; }

        [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
        public decimal QuotedPrice { get; init; }

        [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
        public int? QuotedMaybe { get; init; }

        [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
        public List<int> QuotedList { get; init; } = [];

        [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long QuotedOmit { get; init; }

        [JsonIgnore]
        public string Skipped { get; init; } = "";

        [JsonPropertyName("content-type")]
        public string ContentType { get; init; } = "";

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public string? Never { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenReading)]
        public int WhenReading { get; init; }
    }

    private class ConformBase
    {
        public string Identifier { get; init; } = "";

        public string Shade { get; init; } = "";
    }

    private class ConformDeep : ConformBase
    {
        public int Level { get; init; }
    }

    private sealed class ConformInheritance : ConformDeep
    {
        public new int? Shade { get; init; }

        public ConformBase Tagged { get; init; } = new();
    }

    private sealed class ConformSpecial
    {
        public DateTimeOffset At { get; init; }

        public Guid Identifier { get; init; }

        public DateOnly Day { get; init; }

        public TimeOnly Time { get; init; }

        public TimeSpan Duration { get; init; }

        public Uri Link { get; init; } = new("https://www.architecturekit.io");

        public ConformStatus Status { get; init; }

        public ConformPermissions Permissions { get; init; }

        public ConformGenre Genre { get; init; }

        public ConformPriority Priority { get; init; }

        public Dictionary<ConformStatus, int> ByStatus { get; init; } = [];

        public Dictionary<DateOnly, string> ByDay { get; init; } = [];

        public List<DateTimeOffset> Instants { get; init; } = [];
    }

    private sealed class ConformAnyValues
    {
        public object Payload { get; init; } = false;

        public object? Maybe { get; init; }

        public JsonElement Element { get; init; } = JsonSerializer.SerializeToElement(false);

        public JsonElement? MaybeElement { get; init; }

        public JsonNode Node { get; init; } = new JsonObject();

        public List<object?> Payloads { get; init; } = [];

        public Dictionary<string, object?> PayloadsByName { get; init; } = [];

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public object? Optional { get; init; }
    }

    private record struct ConformPosition(int X, int Y);

    private enum ConformStatus
    {
        Borrowed,
        OnHold,
        Returned,
    }

    [Flags]
    private enum ConformPermissions
    {
        None = 0,
        Read = 1,
        Write = 2,
        Delete = 4,
    }

    private enum ConformGenre
    {
        [JsonStringEnumMemberName("sci-fi")]
        ScienceFiction,

        Fantasy,
    }

    [JsonConverter(typeof(JsonNumberEnumConverter<ConformPriority>))]
    private enum ConformPriority
    {
        Low,
        Normal,
        High,
    }
}
