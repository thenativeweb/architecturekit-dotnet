using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Xunit;

namespace ArchitectureKit.Tests;

public class SchemasTests
{
    [Fact]
    public void DescribesAClassAsAnObjectWithItsProperties()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"title": {"type": "string"}, "pages": {"type": "integer"}},
             "required": ["title", "pages"]}
            """, Schemas.Derive<Book>());
    }

    [Fact]
    public void DescribesTheBasicTypes()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {
               "flag": {"type": "boolean"},
               "tiny": {"type": "integer"}, "unsignedTiny": {"type": "integer"},
               "small": {"type": "integer"}, "unsignedSmall": {"type": "integer"},
               "medium": {"type": "integer"}, "unsignedMedium": {"type": "integer"},
               "big": {"type": "integer"}, "unsignedBig": {"type": "integer"},
               "ratio": {"type": "number"}, "amount": {"type": "number"}, "price": {"type": "number"},
               "text": {"type": "string"}, "letter": {"type": "string"}},
             "required": ["flag", "tiny", "unsignedTiny", "small", "unsignedSmall", "medium", "unsignedMedium",
               "big", "unsignedBig", "ratio", "amount", "price", "text", "letter"]}
            """, Schemas.Derive<BasicTypes>());
    }

    [Fact]
    public void NamesAPropertyInCamelCaseUnlessItIsNamedExplicitly()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"bookTitle": {"type": "string"}, "content-type": {"type": "string"}, "$ref": {"type": "string"}},
             "required": ["bookTitle", "content-type", "$ref"]}
            """, Schemas.Derive<Names>());
    }

    [Fact]
    public void DescribesWhatIsWrittenAndLeavesOutWhatIsNot()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"title": {"type": "string"}, "total": {"type": "integer"},
               "included": {"type": "integer"}, "includedField": {"type": "integer"}},
             "required": ["title", "total", "included", "includedField"]}
            """, Schemas.Derive<Visibility>());
    }

    [Fact]
    public void MakesPropertiesThatAreLeftOutWhenNullOrDefaultOptional()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"title": {"type": "string"}, "subtitle": {"type": "string"}, "edition": {"type": "integer"},
               "never": {"type": "integer"}, "whenReading": {"type": "integer"}},
             "required": ["title", "never", "whenReading"]}
            """, Schemas.Derive<Optionals>());
    }

    [Fact]
    public void LeavesOutRequiredForAnObjectWithoutRequiredProperties()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false, "properties": {"subtitle": {"type": "string"}}}
            """, Schemas.Derive<OnlyOptional>());
    }

    [Fact]
    public void DescribesAnEmptyClassAsAnObjectWithoutProperties()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false, "properties": {}}
            """, Schemas.Derive<Empty>());
    }

    [Fact]
    public void MakesANumberThatIsWrittenAsTextAString()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {
               "pages": {"type": "string"},
               "edition": {"anyOf": [{"type": "string"}, {"type": "null"}]},
               "optional": {"type": "string"},
               "ratio": {"type": "string"},
               "scores": {"type": "array", "items": {"type": "string"}},
               "counts": {"type": "object", "additionalProperties": {"type": "string"}},
               "plain": {"type": "integer"}},
             "required": ["pages", "edition", "ratio", "scores", "counts", "plain"]}
            """, Schemas.Derive<NumbersAsText>());
    }

    [Fact]
    public void AppliesTheNumberHandlingOfATypeToItsOwnPropertiesOnly()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {
               "pages": {"type": "string"},
               "scores": {"type": "array", "items": {"type": "string"}},
               "strict": {"type": "integer"},
               "address": {"type": "object", "additionalProperties": false,
                 "properties": {"number": {"type": "integer"}}, "required": ["number"]}},
             "required": ["pages", "scores", "strict", "address"]}
            """, Schemas.Derive<AllNumbersAsText>());
    }

    [Fact]
    public void DescribesACollectionAsAnArrayThatMayBeNullOnlyIfItIsDeclaredSo()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {
               "tags": {"type": "array", "items": {"type": "string"}},
               "scores": {"type": "array", "items": {"type": "integer"}},
               "readers": {"type": "array", "items": {"type": "string"}},
               "isbns": {"type": "array", "items": {"type": "string"}},
               "pages": {"type": "array", "items": {"type": "integer"}},
               "shelves": {"type": "array", "items": {"type": "array", "items": {"type": "integer"}}},
               "notes": {"anyOf": [{"type": "array", "items": {"type": "string"}}, {"type": "null"}]},
               "remarks": {"type": "array", "items": {"anyOf": [{"type": "string"}, {"type": "null"}]}}},
             "required": ["tags", "scores", "readers", "isbns", "pages", "shelves", "notes", "remarks"]}
            """, Schemas.Derive<Collections>());
    }

    [Fact]
    public void NeverAllowsNullForAnOptionalProperty()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {
               "tags": {"type": "array", "items": {"type": "string"}},
               "counts": {"type": "object", "additionalProperties": {"type": "integer"}},
               "note": {"type": "string"},
               "data": {"type": "string"},
               "edition": {"type": "integer"}}}
            """, Schemas.Derive<OptionalNullables>());
    }

    [Fact]
    public void DescribesAByteArrayAsAString()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"data": {"type": "string"}, "maybe": {"anyOf": [{"type": "string"}, {"type": "null"}]}},
             "required": ["data", "maybe"]}
            """, Schemas.Derive<Bytes>());
    }

    [Fact]
    public void DescribesADictionaryAsAnObjectWithAdditionalProperties()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {
               "byName": {"type": "object", "additionalProperties": {"type": "integer"}},
               "byNumber": {"type": "object", "additionalProperties": {"type": "string"}},
               "byStatus": {"type": "object", "additionalProperties": {"type": "string"}},
               "byIdentifier": {"type": "object", "additionalProperties": {"anyOf": [{"type": "string"}, {"type": "null"}]}},
               "maybe": {"anyOf": [{"type": "object", "additionalProperties": {"type": "boolean"}}, {"type": "null"}]}},
             "required": ["byName", "byNumber", "byStatus", "byIdentifier", "maybe"]}
            """, Schemas.Derive<Dictionaries>());
    }

    [Fact]
    public void AcceptsTheKeysThatCanBeWrittenAsPropertyNames()
    {
        var schema = Schemas.Derive<DictionaryKeys>();

        Assert.Equal(13, schema["properties"]?.AsObject().Count);
    }

    [Fact]
    public void DescribesANullableValueAsWhatItHoldsWhichMayBeNull()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {
               "edition": {"anyOf": [{"type": "integer"}, {"type": "null"}]},
               "note": {"anyOf": [{"type": "string"}, {"type": "null"}]},
               "address": {"anyOf": [{"type": "object", "additionalProperties": false,
                 "properties": {"city": {"type": "string"}}, "required": ["city"]}, {"type": "null"}]},
               "position": {"anyOf": [{"type": "object", "additionalProperties": false,
                 "properties": {"x": {"type": "integer"}}, "required": ["x"]}, {"type": "null"}]}},
             "required": ["edition", "note", "address", "position"]}
            """, Schemas.Derive<Nullables>());
    }

    [Fact]
    public void DescribesADateTimeOffsetAsADateTimeString()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {
               "at": {"type": "string", "format": "date-time"},
               "until": {"anyOf": [{"type": "string", "format": "date-time"}, {"type": "null"}]},
               "checked": {"type": "string", "format": "date-time"}},
             "required": ["at", "until"]}
            """, Schemas.Derive<Times>());
    }

    [Fact]
    public void DescribesOtherValuesThatAreWrittenAsTextAsStringsWithoutAFormat()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"identifier": {"type": "string"}, "day": {"type": "string"}, "time": {"type": "string"},
               "duration": {"type": "string"}, "link": {"type": "string"}},
             "required": ["identifier", "day", "time", "duration", "link"]}
            """, Schemas.Derive<TextValues>());
    }

    [Fact]
    public void DescribesAnEnumAsTextWithoutItsValuesUnlessItIsWrittenAsANumber()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {
               "status": {"type": "string"},
               "previous": {"anyOf": [{"type": "string"}, {"type": "null"}]},
               "permissions": {"type": "string"},
               "named": {"type": "string"},
               "priority": {"type": "integer"},
               "asNumber": {"type": "integer"},
               "asText": {"type": "string"}},
             "required": ["status", "previous", "permissions", "named", "priority", "asNumber", "asText"]}
            """, Schemas.Derive<Enums>());
    }

    [Fact]
    public void AllowsAnyValueForAnObjectAJsonElementAndAJsonNode()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {
               "payload": {},
               "maybe": {"anyOf": [{}, {"type": "null"}]},
               "element": {},
               "node": {}},
             "required": ["payload", "maybe", "element", "node"]}
            """, Schemas.Derive<AnyValues>());
        SchemaAssert.Equal("{}", Schemas.Derive<JsonElement>());
    }

    [Fact]
    public void DescribesAPropertyTypeByItsOwnSchema()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {
               "country": {"type": "string", "pattern": "^[A-Z]{2}$"},
               "visited": {"type": "array", "items": {"type": "string", "pattern": "^[A-Z]{2}$"}},
               "home": {"anyOf": [{"type": "string", "pattern": "^[A-Z]{2}$"}, {"type": "null"}]},
               "byCity": {"type": "object", "additionalProperties": {"type": "string", "pattern": "^[A-Z]{2}$"}}},
             "required": ["country", "visited", "home", "byCity"]}
            """, Schemas.Derive<WithOwnSchemas>());
    }

    [Fact]
    public void DescribesAPropertyOfAGenericTypeByItsOwnSchema()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"label": {"type": "object", "additionalProperties": false,
               "properties": {"value": {}}, "required": ["value"]}},
             "required": ["label"]}
            """, Schemas.Derive<WithGenericOwnSchema>());
    }

    // An own schema may start from the derived one and extend it, here by a limit that the derived
    // one cannot say.
    [Fact]
    public void DescribesAPropertyTypeByAnOwnSchemaThatStartsFromTheDerivedOne()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"address": {"type": "object", "additionalProperties": false,
               "properties": {"city": {"type": "string", "maxLength": 100}}, "required": ["city"]}},
             "required": ["address"]}
            """, Schemas.Derive<WithShortCity>());
    }

    [Fact]
    public void DoesNotUseTheOwnSchemaOfTheTypeItself()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"amount": {"type": "number"}}, "required": ["amount"]}
            """, Schemas.Derive<Money>());
    }

    [Fact]
    public void DescribesANestedClassAsAnObject()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"address": {"type": "object", "additionalProperties": false,
               "properties": {"city": {"type": "string"}}, "required": ["city"]}},
             "required": ["address"]}
            """, Schemas.Derive<Nested>());
    }

    [Fact]
    public void DescribesATypeThatNestsTheSameTypeTwice()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {
               "home": {"type": "object", "additionalProperties": false,
                 "properties": {"city": {"type": "string"}}, "required": ["city"]},
               "work": {"type": "object", "additionalProperties": false,
                 "properties": {"city": {"type": "string"}}, "required": ["city"]}},
             "required": ["home", "work"]}
            """, Schemas.Derive<TwoAddresses>());
    }

    [Fact]
    public void IncludesThePropertiesOfABaseClassInTheOrderInWhichTheyAreWritten()
    {
        var written = JsonSerializer.Serialize(new Audited(), JsonFormat.Options);

        Assert.Equal("""{"title":"","by":""}""", written);
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"by": {"type": "string"}, "title": {"type": "string"}},
             "required": ["title", "by"]}
            """, Schemas.Derive<Audited>());
    }

    [Fact]
    public void LetsAPropertyThatHidesAnInheritedOneWin()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"by": {"type": "integer"}}, "required": ["by"]}
            """, Schemas.Derive<AuditedByNumber>());
    }

    [Fact]
    public void DescribesARecordAndAStruct()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"title": {"type": "string"}, "pages": {"type": "integer"}},
             "required": ["title", "pages"]}
            """, Schemas.Derive<BookRecord>());
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"x": {"type": "integer"}}, "required": ["x"]}
            """, Schemas.Derive<Position>());
    }

    [Fact]
    public void DescribesAGenericTypeForItsArguments()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"item": {"type": "integer"}, "items": {"type": "array", "items": {"type": "integer"}}},
             "required": ["item", "items"]}
            """, Schemas.Derive<Box<int>>());
    }

    [Fact]
    public void DescribesAValueOnItsOwn()
    {
        SchemaAssert.Equal("""{"type": "integer"}""", Schemas.Derive<int>());
        SchemaAssert.Equal("""{"anyOf": [{"type": "integer"}, {"type": "null"}]}""", Schemas.Derive<int?>());
        SchemaAssert.Equal("""{"type": "string"}""", Schemas.Derive<string>());
    }

    [Fact]
    public void AllowsNullForAPropertyWhoseNullabilityIsUnknown()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {
               "title": {"anyOf": [{"type": "string"}, {"type": "null"}]},
               "tags": {"anyOf": [{"type": "array", "items": {"anyOf": [{"type": "string"}, {"type": "null"}]}}, {"type": "null"}]},
               "pages": {"type": "integer"}},
             "required": ["title", "tags", "pages"]}
            """, Schemas.Derive<WithoutNullableContext>());
    }

    [Fact]
    public void ReturnsASchemaThatBelongsToTheCaller()
    {
        var derived = Schemas.Derive<Address>();
        derived["properties"]?["city"]?.AsObject().Add("changed", true);

        var withOwnSchema = Schemas.Derive<HasCountry>();
        withOwnSchema["properties"]?["country"]?.AsObject().Add("changed", true);

        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"city": {"type": "string"}}, "required": ["city"]}
            """, Schemas.Derive<Address>());
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"country": {"type": "string", "pattern": "^[A-Z]{2}$"}}, "required": ["country"]}
            """, Schemas.Derive<HasCountry>());
    }

    [Fact]
    public void UsesAnOwnSchemaThatIsReturnedAgainAndAgainWithoutChangingIt()
    {
        var first = Schemas.Derive<HasSharedSchema>();
        first["properties"]?["value"]?.AsObject().Add("changed", true);

        SchemaAssert.Equal("""{"type": "string"}""", SharedSchema.Schema);
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"value": {"type": "string"}}, "required": ["value"]}
            """, Schemas.Derive<HasSharedSchema>());
    }

    private sealed class Book
    {
        public string Title { get; init; } = "";

        public int Pages { get; init; }
    }

    private sealed class BasicTypes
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

    private sealed class Names
    {
        public string BookTitle { get; init; } = "";

        [JsonPropertyName("content-type")]
        public string ContentType { get; init; } = "";

        [JsonPropertyName("$ref")]
        public string Reference { get; init; } = "";
    }

    private sealed class Visibility
    {
        public string Title { get; init; } = "";

        public int Total => 42;

        [JsonInclude]
        internal int Included { get; init; }

        [JsonInclude]
        public int IncludedField = 1;

        public int NotIncludedField = 2;

        [JsonIgnore]
        public string Ignored { get; init; } = "";

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
        public string IgnoredWhenWriting { get; init; } = "";

        public int WriteOnly
        {
            set
            {
            }
        }

        internal string Hidden { get; init; } = "";
    }

    private sealed class Optionals
    {
        public string Title { get; init; } = "";

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Subtitle { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Edition { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public int Never { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenReading)]
        public int WhenReading { get; init; }
    }

    private sealed class OnlyOptional
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Subtitle { get; init; }
    }

    private sealed class Empty
    {
    }

    private sealed class NumbersAsText
    {
        [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
        public int Pages { get; init; }

        [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
        public int? Edition { get; init; }

        [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? Optional { get; init; }

        [JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowNamedFloatingPointLiterals)]
        public double Ratio { get; init; }

        [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
        public List<int> Scores { get; init; } = [];

        [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
        public Dictionary<string, long> Counts { get; init; } = [];

        public int Plain { get; init; }
    }

    [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
    private sealed class AllNumbersAsText
    {
        public int Pages { get; init; }

        public int[] Scores { get; init; } = [];

        [JsonNumberHandling(JsonNumberHandling.Strict)]
        public int Strict { get; init; }

        public StreetAddress Address { get; init; } = new();
    }

    private sealed class StreetAddress
    {
        public int Number { get; init; }
    }

    private sealed class Collections
    {
        public List<string> Tags { get; init; } = [];

        public int[] Scores { get; init; } = [];

        public IReadOnlyList<string> Readers { get; init; } = [];

        public HashSet<string> Isbns { get; init; } = [];

        public ImmutableArray<int> Pages { get; init; } = [];

        public List<List<int>> Shelves { get; init; } = [];

        public List<string>? Notes { get; init; }

        public List<string?> Remarks { get; init; } = [];
    }

    private sealed class OptionalNullables
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? Tags { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, int>? Counts { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Note { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public byte[]? Data { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int? Edition { get; init; }
    }

    private sealed class Bytes
    {
        public byte[] Data { get; init; } = [];

        public byte[]? Maybe { get; init; }
    }

    private sealed class Dictionaries
    {
        public Dictionary<string, int> ByName { get; init; } = [];

        public Dictionary<int, string> ByNumber { get; init; } = [];

        public IReadOnlyDictionary<LendingStatus, string> ByStatus { get; init; } = new Dictionary<LendingStatus, string>();

        public Dictionary<Guid, string?> ByIdentifier { get; init; } = [];

        public Dictionary<string, bool>? Maybe { get; init; }
    }

    private sealed class DictionaryKeys
    {
        public Dictionary<string, int> Text { get; init; } = [];

        public Dictionary<char, int> Letter { get; init; } = [];

        public Dictionary<bool, int> Flag { get; init; } = [];

        public Dictionary<byte, int> Number { get; init; } = [];

        public Dictionary<ulong, int> BigNumber { get; init; } = [];

        public Dictionary<decimal, int> Price { get; init; } = [];

        public Dictionary<LendingStatus, int> Status { get; init; } = [];

        public Dictionary<Guid, int> Identifier { get; init; } = [];

        public Dictionary<DateTimeOffset, int> At { get; init; } = [];

        public Dictionary<DateOnly, int> Day { get; init; } = [];

        public Dictionary<TimeOnly, int> Time { get; init; } = [];

        public Dictionary<TimeSpan, int> Duration { get; init; } = [];

        public Dictionary<Uri, int> Link { get; init; } = [];
    }

    private sealed class Nullables
    {
        public int? Edition { get; init; }

        public string? Note { get; init; }

        public Address? Address { get; init; }

        public Position? Position { get; init; }
    }

    private sealed class Times
    {
        public DateTimeOffset At { get; init; }

        public DateTimeOffset? Until { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DateTimeOffset? Checked { get; init; }
    }

    private sealed class TextValues
    {
        public Guid Identifier { get; init; }

        public DateOnly Day { get; init; }

        public TimeOnly Time { get; init; }

        public TimeSpan Duration { get; init; }

        public Uri Link { get; init; } = new("https://www.architecturekit.io");
    }

    private sealed class Enums
    {
        public LendingStatus Status { get; init; }

        public LendingStatus? Previous { get; init; }

        public Permissions Permissions { get; init; }

        public NamedByConverter Named { get; init; }

        public Priority Priority { get; init; }

        [JsonConverter(typeof(JsonNumberEnumConverter<LendingStatus>))]
        public LendingStatus AsNumber { get; init; }

        [JsonConverter(typeof(JsonStringEnumConverter<LendingStatus>))]
        public LendingStatus AsText { get; init; }
    }

    private sealed class AnyValues
    {
        public object Payload { get; init; } = new();

        public object? Maybe { get; init; }

        public JsonElement Element { get; init; }

        public JsonNode Node { get; init; } = new JsonObject();
    }

    private sealed class WithOwnSchemas
    {
        public Country Country { get; init; } = new("DE");

        public List<Country> Visited { get; init; } = [];

        public Country? Home { get; init; }

        public Dictionary<string, Country> ByCity { get; init; } = [];
    }

    private sealed class WithGenericOwnSchema
    {
        public Labeled<string> Label { get; init; } = new();
    }

    private sealed class ShortAddress : IDescribesSchema
    {
        public string City { get; init; } = "";

        public static JsonObject Schema
        {
            get
            {
                var derived = Schemas.Derive<ShortAddress>();
                derived["properties"]!["city"]!["maxLength"] = 100;

                return derived;
            }
        }
    }

    private sealed class WithShortCity
    {
        public ShortAddress Address { get; init; } = new();
    }

    private sealed class HasCountry
    {
        public Country Country { get; init; } = new("DE");
    }

    private sealed class Nested
    {
        public Address Address { get; init; } = new();
    }

    private sealed class TwoAddresses
    {
        public Address Home { get; init; } = new();

        public Address Work { get; init; } = new();
    }

    private class Audit
    {
        public string By { get; init; } = "";
    }

    private sealed class Audited : Audit
    {
        public string Title { get; init; } = "";
    }

    private sealed class AuditedByNumber : Audit
    {
        public new int By { get; init; }
    }

    private sealed record BookRecord(string Title, int Pages);

    private record struct Position(int X);

    private sealed class Box<TItem>
    {
        public TItem? Item { get; init; }

        public List<TItem> Items { get; init; } = [];
    }

    private sealed class SharedSchema : IDescribesSchema
    {
        private static readonly JsonObject _schema = new() { ["type"] = "string" };

        // The schema is returned as the same instance every time, so that a test can tell whether
        // the kit changes it.
        public static JsonObject Schema => _schema;
    }

    private sealed class HasSharedSchema
    {
        public SharedSchema Value { get; init; } = new();
    }

    private enum LendingStatus
    {
        Borrowed,
        Returned,
    }

    [Flags]
    private enum Permissions
    {
        None = 0,
        Read = 1,
        Write = 2,
    }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    private enum NamedByConverter
    {
        First,
    }

    [JsonConverter(typeof(JsonNumberEnumConverter<Priority>))]
    private enum Priority
    {
        Low,
        High,
    }
}

// The code that declares a type may have no nullable context, for example because it was written
// before nullable reference types existed. Its reference types may be null then, so this type is
// declared without one on purpose.
#nullable disable
internal sealed class WithoutNullableContext
{
    public string Title { get; init; }

    public System.Collections.Generic.List<string> Tags { get; init; }

    public int Pages { get; init; }
}
#nullable restore
