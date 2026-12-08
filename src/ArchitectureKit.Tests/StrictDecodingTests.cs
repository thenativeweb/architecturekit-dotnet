using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static ArchitectureKit.Tests.BodyOfTests;

namespace ArchitectureKit.Tests;

public class StrictDecodingTests
{
    private const string ExampleTime = "'2026-10-05T12:00:00Z'";

    public sealed record StockLevel
    {
        public long Count { get; init; }

        public sbyte Shelf { get; init; }

        public ulong Copies { get; init; }

        public byte Floor { get; init; }

        public short Aisle { get; init; }

        public ushort Rack { get; init; }

        public uint Pieces { get; init; }

        public float Weight { get; init; }

        public double Price { get; init; }

        public decimal Amount { get; init; }

        public Half Ratio { get; init; }

        public List<double>? Prices { get; init; }

        public TimeSpan LoanTime { get; init; }

        public List<PreviewItem>? Items { get; init; }
    }

    public sealed record Inventory
    {
        public Dictionary<long, long>? Stock { get; init; }

        public Dictionary<byte, string>? Floors { get; init; }

        public Dictionary<double, string>? Weights { get; init; }

        public List<Dictionary<long, long>>? Shelves { get; init; }

        public Dictionary<DateTimeOffset, long>? Returns { get; init; }

        public Dictionary<bool, string>? ByAvailability { get; init; }

        public Dictionary<Guid, string>? ById { get; init; }
    }

    public sealed record Loan
    {
        public DateTimeOffset DueOn { get; init; }

        public DateTimeOffset? ReturnedAt { get; init; }

        public List<DateTimeOffset>? Reminders { get; init; }

        public long Count { get; init; }
    }

    public sealed record Cover
    {
        public byte[]? Image { get; init; }
    }

    public sealed record Dotted
    {
        [JsonPropertyName("shelf.row")]
        public int ShelfRow { get; init; }
    }

    public sealed record Collision
    {
        public ShelfPosition? Shelf { get; init; }

        [JsonPropertyName("shelf.row")]
        public bool IsLent { get; init; }
    }

    public sealed record ShelfPosition
    {
        public int Row { get; init; }
    }

    public enum Genre
    {
        Fiction,
        Poetry,
    }

    public sealed record Classification
    {
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public Genre Kind { get; init; }

        public Genre Number { get; init; }

        public Guid Id { get; init; }

        public DateOnly PublishedOn { get; init; }
    }

    public sealed record Book(string Title, int Pages, string Language = "en")
    {
        public required string Isbn { get; init; }

        public string? Subtitle { get; init; }
    }

    public sealed record Shipment(DeliveryAddress Delivery);

    public sealed record DeliveryAddress(string Address);

    public sealed record CatalogEntry
    {
        public Isbn Isbn { get; init; }

        public Annotations? Annotations { get; init; }

        public Price? Price { get; init; }

        public long Count { get; init; }

        public Labelled? Label { get; init; }

        public Dictionary<Isbn, long>? ByIsbn { get; init; }

        public Dictionary<string, long>? ByName { get; init; }

        public List<long>? Ranks { get; init; }

        public DeliveryAddress? Shelf { get; init; }

        public Ratings? Ratings { get; init; }

        public Labels? Labels { get; init; }
    }

    // Decodes itself, and refuses anything but 13 digits, also null.
    [JsonConverter(typeof(IsbnConverter))]
    public readonly record struct Isbn(string Digits);

    public sealed class IsbnConverter : JsonConverter<Isbn>
    {
        public override bool HandleNull => true;

        public override Isbn Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var digits = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
            if (digits is null || digits.Length != 13)
            {
                throw new JsonException("An ISBN has 13 digits.");
            }

            return new Isbn(digits);
        }

        public override Isbn ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Read(ref reader, typeToConvert, options);

        public override void Write(Utf8JsonWriter writer, Isbn value, JsonSerializerOptions options) => writer.WriteStringValue(value.Digits);

        public override void WriteAsPropertyName(Utf8JsonWriter writer, Isbn value, JsonSerializerOptions options) => writer.WritePropertyName(value.Digits);
    }

    // Decodes itself from JSON text in a string, and fails with an exception of System.Text.Json
    // if it is none, whose path points into the string rather than into the body.
    [JsonConverter(typeof(AnnotationsConverter))]
    public sealed record Annotations(Dictionary<string, string> Values);

    public sealed class AnnotationsConverter : JsonConverter<Annotations>
    {
        public override Annotations Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString() ?? "", options) ?? []);

        public override void Write(Utf8JsonWriter writer, Annotations value, JsonSerializerOptions options) => throw new NotSupportedException();
    }

    // Decodes itself with System.Text.Json, as a type does that checks its members once they are
    // decoded, and fails with its exception, whose path points into the JSON text of the price.
    [JsonConverter(typeof(PriceConverter))]
    public sealed record Price(int Amount, string Currency);

    public sealed record PlainPrice
    {
        public int Amount { get; init; }

        public string Currency { get; init; } = "";
    }

    public sealed class PriceConverter : JsonConverter<Price>
    {
        public override Price Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var plain = JsonSerializer.Deserialize<PlainPrice>(ref reader, options) ?? new PlainPrice();

            return new Price(plain.Amount, plain.Currency);
        }

        public override void Write(Utf8JsonWriter writer, Price value, JsonSerializerOptions options) => throw new NotSupportedException();
    }

    // Decodes itself from JSON text in a string, as Annotations does, but with a reader of JSON
    // text, whose exception has no path, rather than with the serializer.
    [JsonConverter(typeof(RatingsConverter))]
    public sealed record Ratings(int Count);

    public sealed class RatingsConverter : JsonConverter<Ratings>
    {
        public override Ratings Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.Parse(reader.GetString() ?? "", new JsonDocumentOptions { AllowDuplicateProperties = false });

            return new Ratings(document.RootElement.EnumerateObject().Count());
        }

        public override void Write(Utf8JsonWriter writer, Ratings value, JsonSerializerOptions options) => throw new NotSupportedException();
    }

    // Refuses any list of labels, with an exception that says that a name occurs twice, without
    // pointing to one.
    [JsonConverter(typeof(LabelsConverter))]
    public sealed record Labels(List<string> Names);

    public sealed class LabelsConverter : JsonConverter<Labels>
    {
        public override Labels Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new JsonException("A label occurs twice.");

        public override void Write(Utf8JsonWriter writer, Labels value, JsonSerializerOptions options) => throw new NotSupportedException();
    }

    // Decodes itself, and takes any value, so its members say nothing about the names that it
    // takes.
    [JsonConverter(typeof(LedgerConverter))]
    public sealed record Ledger
    {
        public long Count { get; init; }

        public ReadingList? Entry { get; init; }
    }

    public sealed class LedgerConverter : JsonConverter<Ledger>
    {
        public override Ledger Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            reader.Skip();

            return new Ledger();
        }

        public override void Write(Utf8JsonWriter writer, Ledger value, JsonSerializerOptions options) => throw new NotSupportedException();
    }

    // Refuses anything with an exception whose text names what is wrong, around another one.
    [JsonConverter(typeof(LabelledConverter))]
    public sealed record Labelled(string Text);

    public sealed class LabelledConverter : JsonConverter<Labelled>
    {
        public override Labelled Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new JsonException("A label has letters only.", new FormatException("Not a label."));

        public override void Write(Utf8JsonWriter writer, Labelled value, JsonSerializerOptions options) => throw new NotSupportedException();
    }

    // Fails with an exception that is no JsonException, which is a programming error.
    [JsonConverter(typeof(BrokenConverter))]
    public sealed record Broken(string Text);

    public sealed class BrokenConverter : JsonConverter<Broken>
    {
        public override Broken Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new FormatException("The converter is broken.");

        public override void Write(Utf8JsonWriter writer, Broken value, JsonSerializerOptions options) => throw new NotSupportedException();
    }

    public sealed record Measurement
    {
        public IDisposable? Source { get; init; }
    }

    [JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
    [JsonDerivedType(typeof(Paperback), "paperback")]
    public abstract record Edition;

    public sealed record Paperback : Edition
    {
        public int Pages { get; init; }
    }

    public sealed record Release
    {
        public long Count { get; init; }

        public Edition? Edition { get; init; }
    }

    public sealed class Extensible
    {
        public int Count { get; init; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Rest { get; set; }
    }

    public sealed record ReadingList
    {
        public long Count { get; init; }

        public List<string>? Titles { get; init; }

        public List<string?>? Notes { get; init; }

        public List<int?>? Ratings { get; init; }

        public string[]? Authors { get; init; }

        public Dictionary<string, string>? ByIsbn { get; init; }

        public List<List<string>>? Shelves { get; init; }

        public List<PreviewItem>? Items { get; init; }

        public List<object>? Anything { get; init; }
    }

    private static Exchange Posting(string body) => new Exchange().WithBody("application/json", body);

    private static Task<TBody> DecodeAsync<TBody>(string body) => HttpApi.BodyOfAsync<TBody>(Posting(body).HttpContext);

    private static Task<MalformedRequestException> MalformedAsync<TBody>(string body) =>
        Assert.ThrowsAsync<MalformedRequestException>(() => DecodeAsync<TBody>(body));

    private static async Task AssertMalformedAsync<TBody>(string body, string message)
    {
        var exception = await MalformedAsync<TBody>(body);

        Assert.Equal(message, exception.Message);
    }

    // The words of the decoder name the types of .NET and positions in the body, such as "The JSON
    // value could not be converted to System.Int32. Path: $.quantity | LineNumber: 0", which the
    // caller does not know.
    [Theory]
    [InlineData("", "The body is empty.")]
    [InlineData(" \t\r\n", "The body is empty.")]
    [InlineData("not json", "The body is not valid JSON.")]
    [InlineData("""{"customerId":"42" """, "The body is not valid JSON.")]
    [InlineData("""{"customerId":}""", "The body is not valid JSON.")]
    [InlineData("""{"customerId":"42",}""", "The body is not valid JSON.")]
    [InlineData("{'customerId':'42'}", "The body is not valid JSON.")]
    [InlineData("\f{}", "The body is not valid JSON.")]
    [InlineData("""{"customerId":"42" /* a comment */}""", "The body is not valid JSON.")]
    [InlineData("""{"customerId":"42","quantiy":3}""", "The field 'quantiy' is unknown.")]
    [InlineData("""{"delivery":{"adress":"Main Street 1"}}""", "The field 'adress' is unknown.")]
    [InlineData("""{"items":[{"bookId":"1","isbn":"2"}]}""", "The field 'isbn' is unknown.")]
    [InlineData("""{"quan\"tity":3}""", "The field 'quan\"tity' is unknown.")]
    [InlineData("""{"quan'tity":3}""", "The field 'quan\\'tity' is unknown.")]
    [InlineData("""{"quantity":"three"}""", "The field 'quantity' must be a number.")]
    [InlineData("""{"quantity":"3"}""", "The field 'quantity' must be a number.")]
    [InlineData("""{"customerId":42}""", "The field 'customerId' must be a string.")]
    [InlineData("""{"isGift":"yes"}""", "The field 'isGift' must be a boolean.")]
    [InlineData("""{"items":{}}""", "The field 'items' must be an array.")]
    [InlineData("""{"delivery":[]}""", "The field 'delivery' must be an object.")]
    [InlineData("""{"byWarehouse":{"north":["Main Street 1"]}}""", "The field 'byWarehouse.north' must be an object.")]
    [InlineData("""{"delivery":{"address":1}}""", "The field 'delivery.address' must be a string.")]
    [InlineData("""{"items":[{"bookId":"1"},{"bookId":2}]}""", "The field 'items.1.bookId' must be a string.")]
    [InlineData("[]", "The body must be an object.")]
    [InlineData("""{"quantity":1e400}""", "The field 'quantity' is out of range.")]
    [InlineData("""{"quantity":1.5}""", "The field 'quantity' must be an integer.")]
    [InlineData("""{"quantiy":3,"quantity":"three"}""", "The field 'quantiy' is unknown.")]
    [InlineData("""{"quantity":"three","quantiy":3}""", "The field 'quantity' must be a number.")]

    // The whole body has to be JSON before anything is decoded, so a mistake in the JSON comes
    // first, wherever it is, and so does a name that occurs twice.
    [InlineData("""{"quantity":"three" """, "The body is not valid JSON.")]
    [InlineData("""{"quantiy":3,"customerId":"42","customerId":"43"}""", "The field 'customerId' occurs twice.")]
    [InlineData("""{"quantity":"three","quantity":"four"}""", "The field 'quantity' occurs twice.")]
    [InlineData("""{"quantity":"three","QUANTITY":"four"}""", "The field 'QUANTITY' occurs twice.")]

    // A name in another case falls on the same member as an earlier name only in the same object,
    // and only on a member that its object has, so anywhere else it does not occur twice, and is
    // refused for what it is, if at all.
    [InlineData("""{"delivery":{"address":"a"},"ADDRESS":1}""", "The field 'ADDRESS' is unknown.")]
    [InlineData("""{"address":"a","delivery":{"ADDRESS":"b"}}""", "The field 'address' is unknown.")]
    [InlineData("""{"quantity":1,"x":1,"X":2}""", "The field 'x' is unknown.")]
    [InlineData("""{"x":{"quantity":1,"QUANTITY":2}}""", "The field 'x' is unknown.")]
    [InlineData("""{"quantity":{"quantity":1,"QUANTITY":2}}""", "The field 'quantity' must be a number.")]
    public async Task RejectsJsonThatDoesNotFitAndSaysWhyInWordsOfItsOwn(string body, string message)
    {
        await AssertMalformedAsync<PreviewRequest>(body, message);
    }

    [Fact]
    public async Task SaysWhichKindTheBodyAsAWholeHasToBeOrWhyItDoesNotFit()
    {
        var cases = new (Func<Task<MalformedRequestException>> Decode, string Message)[]
        {
            (() => MalformedAsync<PreviewRequest>("[]"), "The body must be an object."),
            (() => MalformedAsync<PreviewRequest>("1"), "The body must be an object."),
            (() => MalformedAsync<PreviewRequest>("\"42\""), "The body must be an object."),
            (() => MalformedAsync<PreviewRequest>("true"), "The body must be an object."),
            (() => MalformedAsync<Edition>("[]"), "The body must be an object."),
            (() => MalformedAsync<Edition>("42"), "The body must be an object."),
            (() => MalformedAsync<Dictionary<string, int>>("[]"), "The body must be an object."),
            (() => MalformedAsync<List<PreviewItem>>("{}"), "The body must be an array."),
            (() => MalformedAsync<PreviewItem[]>("{}"), "The body must be an array."),
            (() => MalformedAsync<string>("42"), "The body must be a string."),
            (() => MalformedAsync<int>("true"), "The body must be a number."),
            (() => MalformedAsync<bool>("1"), "The body must be a boolean."),
            (() => MalformedAsync<int>("1e400"), "The body is out of range."),
            (() => MalformedAsync<double>("1e400"), "The body is out of range."),
            (() => MalformedAsync<int>("1.5"), "The body must be an integer."),
            (() => MalformedAsync<byte[]>("\"!!\""), "The body must be base64."),
            (() => MalformedAsync<DateTimeOffset>("\"tomorrow\""), $"The body must be a time such as {ExampleTime}."),
            (() => MalformedAsync<Dictionary<int, int>>("""{"x":1}"""), "The keys of the body must be numbers."),
            (() => MalformedAsync<Guid>("\"no guid\""), "The body cannot be decoded."),

            // System.Text.Json takes null for no value at all, so a body of null would come out as
            // nothing.
            (() => MalformedAsync<PreviewRequest>("null"), "The body must be an object."),
            (() => MalformedAsync<PreviewRequest>(" \t\r\nnull \t\r\n"), "The body must be an object."),
            (() => MalformedAsync<Dictionary<string, int>>("null"), "The body must be an object."),
            (() => MalformedAsync<List<PreviewItem>>("null"), "The body must be an array."),
            (() => MalformedAsync<string>("null"), "The body must be a string."),
            (() => MalformedAsync<int>("null"), "The body must be a number."),
            (() => MalformedAsync<int?>("null"), "The body must be a number."),
            (() => MalformedAsync<byte[]>("null"), "The body must be a string."),
            (() => MalformedAsync<DateTimeOffset>("null"), "The body must be a string."),

            // A type that decodes itself decides itself what null means.
            (() => MalformedAsync<Isbn>("null"), "An ISBN has 13 digits."),
        };

        foreach (var (decode, message) in cases)
        {
            var exception = await decode();

            Assert.Equal(message, exception.Message);
        }
    }

    [Fact]
    public async Task RefusesABodyOfNullWith400()
    {
        var exception = await MalformedAsync<PreviewRequest>("null");

        Assert.Equal(400, HttpApi.StatusFor(exception));
    }

    // A type whose kind is not clear takes null as any other value, such as object, which takes it
    // for null.
    [Fact]
    public async Task StillTakesNullAsTheBodyForAnObject()
    {
        Assert.Null(await DecodeAsync<object?>("null"));
        Assert.Equal(JsonValueKind.Null, (await DecodeAsync<JsonElement>("null")).ValueKind);
    }

    // A field takes null if its type does, by the annotations of nullable reference types, and
    // refuses it otherwise.
    [Fact]
    public async Task TakesNullForAFieldOnlyIfItsTypeTakesNull()
    {
        var preview = await DecodeAsync<PreviewRequest>("""{"delivery":null,"items":null}""");

        Assert.Equal(new PreviewRequest(), preview);

        await AssertMalformedAsync<PreviewRequest>("""{"customerId":null}""", "The field 'customerId' must be a string.");
        await AssertMalformedAsync<PreviewRequest>("""{"quantity":null}""", "The field 'quantity' must be a number.");
        await AssertMalformedAsync<PreviewRequest>("""{"isGift":null}""", "The field 'isGift' must be a boolean.");
    }

    // So does an item of a list, or a value of a dictionary, which System.Text.Json does not check.
    [Theory]
    [InlineData("""{"titles":["Momo",null]}""", "The field 'titles.1' must be a string.")]
    [InlineData("""{"authors":[null]}""", "The field 'authors.0' must be a string.")]
    [InlineData("""{"byIsbn":{"9783161484100":null}}""", "The field 'byIsbn.9783161484100' must be a string.")]
    [InlineData("""{"shelves":[["Momo"],[null]]}""", "The field 'shelves.1.0' must be a string.")]
    [InlineData("""{"shelves":[null]}""", "The field 'shelves.0' must be an array.")]
    [InlineData("""{"items":[null]}""", "The field 'items.0' must be an object.")]

    // Such an item does not fit where it is, so an earlier failure comes first.
    [InlineData("""{"count":"x","titles":[null]}""", "The field 'count' must be a number.")]
    [InlineData("""{"titles":[null],"count":"x"}""", "The field 'titles.0' must be a string.")]
    public async Task TakesNullForAnItemOnlyIfTheTypeOfItsItemsTakesNull(string body, string message)
    {
        await AssertMalformedAsync<ReadingList>(body, message);
    }

    // The type of the body itself has no annotations, so the kit cannot tell whether its items
    // take null, and object takes null as any other value.
    [Fact]
    public async Task StillTakesNullForAnItemWhereItsTypeTakesNullOrCannotTell()
    {
        var readingList = await DecodeAsync<ReadingList>("""{"notes":[null],"ratings":[null],"anything":[null]}""");

        Assert.Null(Assert.Single(Assert.IsType<List<string?>>(readingList.Notes)));
        Assert.Null(Assert.Single(Assert.IsType<List<int?>>(readingList.Ratings)));
        Assert.Null(Assert.Single(Assert.IsType<List<object>>(readingList.Anything)));
        Assert.Null(Assert.Single(await DecodeAsync<List<string>>("[null]")));
    }

    [Theory]
    [InlineData("null null", "The body holds data after the JSON value.")]
    [InlineData("null {}", "The body holds data after the JSON value.")]
    [InlineData("nul", "The body is not valid JSON.")]
    [InlineData("nulll", "The body holds data after the JSON value.")]
    [InlineData("xnull", "The body is not valid JSON.")]
    [InlineData("\"null\"", "The body must be an object.")]
    [InlineData("[null]", "The body must be an object.")]
    public async Task TellsNullFromABodyThatOnlyStartsOrEndsLikeIt(string body, string message)
    {
        await AssertMalformedAsync<PreviewRequest>(body, message);
    }

    // A number is out of range if it is too large or too small for its type, and an integer has to
    // be written as one, without a fraction or an exponent, which System.Text.Json refuses for an
    // integer even if the number is one.
    [Theory]
    [InlineData("""{"count":1e400}""", "The field 'count' is out of range.")]
    [InlineData("""{"count":-1e400}""", "The field 'count' is out of range.")]
    [InlineData("""{"count":99999999999999999999}""", "The field 'count' is out of range.")]

    // Written as an integer, a number is out of range, even if a double rounds it to the smallest
    // integer that fits.
    [InlineData("""{"count":-9223372036854775809}""", "The field 'count' is out of range.")]
    [InlineData("""{"count":9223372036854775808}""", "The field 'count' is out of range.")]
    [InlineData("""{"count":9.223372036854775808e18}""", "The field 'count' is out of range.")]
    [InlineData("""{"count":-9.223372036854775808e18}""", "The field 'count' must be an integer.")]
    [InlineData("""{"count":1.5}""", "The field 'count' must be an integer.")]
    [InlineData("""{"count":-0.5}""", "The field 'count' must be an integer.")]
    [InlineData("""{"count":1.0}""", "The field 'count' must be an integer.")]
    [InlineData("""{"count":1e2}""", "The field 'count' must be an integer.")]
    [InlineData("""{"count":1E2}""", "The field 'count' must be an integer.")]
    [InlineData("""{"shelf":128}""", "The field 'shelf' is out of range.")]
    [InlineData("""{"shelf":1.28e2}""", "The field 'shelf' is out of range.")]
    [InlineData("""{"shelf":-1.28e2}""", "The field 'shelf' must be an integer.")]
    [InlineData("""{"shelf":-1.29e2}""", "The field 'shelf' is out of range.")]
    [InlineData("""{"copies":-1}""", "The field 'copies' is out of range.")]
    [InlineData("""{"copies":-1.5}""", "The field 'copies' is out of range.")]
    [InlineData("""{"copies":0.0}""", "The field 'copies' must be an integer.")]
    [InlineData("""{"copies":1.5}""", "The field 'copies' must be an integer.")]
    [InlineData("""{"floor":256}""", "The field 'floor' is out of range.")]
    [InlineData("""{"floor":2.56e2}""", "The field 'floor' is out of range.")]
    [InlineData("""{"floor":2.55e2}""", "The field 'floor' must be an integer.")]
    [InlineData("""{"aisle":"x"}""", "The field 'aisle' must be a number.")]
    [InlineData("""{"aisle":32768}""", "The field 'aisle' is out of range.")]
    [InlineData("""{"aisle":-32769}""", "The field 'aisle' is out of range.")]
    [InlineData("""{"rack":"x"}""", "The field 'rack' must be a number.")]
    [InlineData("""{"rack":65536}""", "The field 'rack' is out of range.")]
    [InlineData("""{"rack":-1}""", "The field 'rack' is out of range.")]
    [InlineData("""{"pieces":"x"}""", "The field 'pieces' must be a number.")]
    [InlineData("""{"pieces":4294967296}""", "The field 'pieces' is out of range.")]
    [InlineData("""{"pieces":-1}""", "The field 'pieces' is out of range.")]

    // System.Text.Json would take these for infinity, without a word.
    [InlineData("""{"weight":1e40}""", "The field 'weight' is out of range.")]
    [InlineData("""{"price":1e400}""", "The field 'price' is out of range.")]
    [InlineData("""{"price":-1e400}""", "The field 'price' is out of range.")]
    [InlineData("""{"amount":1e400}""", "The field 'amount' is out of range.")]
    [InlineData("""{"ratio":1e5}""", "The field 'ratio' is out of range.")]
    [InlineData("""{"prices":[1,1e400]}""", "The field 'prices.1' is out of range.")]

    // Such a number is out of range where it is, so an earlier failure comes first.
    [InlineData("""{"count":"x","price":1e400}""", "The field 'count' must be a number.")]
    [InlineData("""{"price":1e400,"count":"x"}""", "The field 'price' is out of range.")]

    // A TimeSpan is a string in JSON, and a number where a string belongs is of the wrong kind,
    // however large.
    [InlineData("""{"loanTime":1.5}""", "The field 'loanTime' must be a string.")]
    [InlineData("""{"items":[{"bookId":1e400}]}""", "The field 'items.0.bookId' must be a string.")]
    public async Task SaysWhichNumberDoesNotFitItsType(string body, string message)
    {
        await AssertMalformedAsync<StockLevel>(body, message);
    }

    [Theory]
    [InlineData("""{"stock":{"x":1}}""", "The keys of the field 'stock' must be numbers.")]
    [InlineData("""{"stock":{ "x" : 1}}""", "The keys of the field 'stock' must be numbers.")]
    [InlineData("""{"stock":{"1":1,"1.5":2}}""", "The keys of the field 'stock' must be numbers.")]
    [InlineData("""{"floors":{"300":"a"}}""", "The keys of the field 'floors' must be numbers.")]
    [InlineData("""{"weights":{"1e400":"a"}}""", "The keys of the field 'weights' must be numbers.")]
    [InlineData("""{"shelves":[{},{"x":1}]}""", "The keys of the field 'shelves.1' must be numbers.")]
    [InlineData("""{"returns":{"yesterday":1}}""", $"The keys of the field 'returns' must be times such as {ExampleTime}.")]
    [InlineData("""{"byAvailability":{"maybe":"a"}}""", "The keys of the field 'byAvailability' must be booleans.")]
    [InlineData("""{"byId":{"x":"a"}}""", "The field 'byId.x' cannot be decoded.")]

    // A value of a map is no key, even where it is a string.
    [InlineData("""{"stock":{"1":"x"}}""", "The field 'stock.1' must be a number.")]
    [InlineData("""{"stock":{"1":1e400}}""", "The field 'stock.1' is out of range.")]
    public async Task SaysWhichKeysOfADictionaryDoNotFitTheirType(string body, string message)
    {
        await AssertMalformedAsync<Inventory>(body, message);
    }

    // JSON is UTF-8, and a string holds characters only, even in a value that takes any JSON.
    [Fact]
    public async Task RefusesTextThatIsNoUtf8AsInvalidJson()
    {
        byte[][] bodies =
        [
            [.. "{\"stock\":{\""u8, 0xff, .. "\":1}}"u8],
            [.. "{\"customerId\":\""u8, 0xff, .. "\"}"u8],
            Encoding.UTF8.GetBytes("{\"customerId\":\"" + "\\" + "uD800\"}"),
        ];

        foreach (var body in bodies)
        {
            var exchange = new Exchange().WithBody("application/json", new System.IO.MemoryStream(body));

            var exception = await Assert.ThrowsAsync<MalformedRequestException>(() => HttpApi.BodyOfAsync<JsonElement>(exchange.HttpContext));

            Assert.Equal("The body is not valid JSON.", exception.Message);
        }
    }

    [Theory]
    [InlineData("""{"dueOn":"tomorrow"}""", $"The field 'dueOn' must be a time such as {ExampleTime}.")]
    [InlineData("""{"returnedAt":"yesterday"}""", $"The field 'returnedAt' must be a time such as {ExampleTime}.")]
    [InlineData("""{"reminders":["2026-10-05T12:00:00Z","soon"]}""", $"The field 'reminders.1' must be a time such as {ExampleTime}.")]
    [InlineData("""{"dueOn":1}""", "The field 'dueOn' must be a string.")]
    public async Task SaysWhichValueIsNoTime(string body, string message)
    {
        await AssertMalformedAsync<Loan>(body, message);
    }

    // System.Text.Json takes a time in its profile of ISO 8601, which allows a date without a time
    // of day, unlike RFC 3339, which Go requires.
    [Fact]
    public async Task TakesATimeAsSystemTextJsonDoes()
    {
        var loan = await DecodeAsync<Loan>("""{"dueOn":"2026-10-05"}""");

        Assert.Equal(new DateTime(2026, 10, 5), loan.DueOn.Date);
    }

    [Fact]
    public async Task KeepsTheExceptionOfParsingATimeInspectable()
    {
        var exception = await MalformedAsync<Loan>("""{"dueOn":"tomorrow"}""");

        var decoding = Assert.IsType<JsonException>(exception.InnerException);
        Assert.Equal("$.dueOn", decoding.Path);
        Assert.IsType<FormatException>(decoding.InnerException);
    }

    [Theory]
    [InlineData("""{"image":42}""", "The field 'image' must be a string.")]
    [InlineData("""{"image":"!!"}""", "The field 'image' must be base64.")]
    [InlineData("""{"image":"QQ"}""", "The field 'image' must be base64.")]
    public async Task SaysThatAnArrayOfBytesTakesAStringInBase64(string body, string message)
    {
        await AssertMalformedAsync<Cover>(body, message);
    }

    // An enum takes the names that its converter writes, and else the numbers of its values, as
    // System.Text.Json writes an enum without a converter.
    [Theory]
    [InlineData("""{"kind":"thriller"}""", "The field 'kind' must be one of 'Fiction', 'Poetry'.")]
    [InlineData("""{"kind":true}""", "The field 'kind' must be a string.")]
    [InlineData("""{"number":"fiction"}""", "The field 'number' must be a number.")]
    [InlineData("""{"number":1e400}""", "The field 'number' is out of range.")]
    [InlineData("""{"number":1.5}""", "The field 'number' must be an integer.")]
    [InlineData("""{"id":"no guid"}""", "The field 'id' cannot be decoded.")]
    [InlineData("""{"id":42}""", "The field 'id' must be a string.")]
    [InlineData("""{"publishedOn":"yesterday"}""", "The field 'publishedOn' cannot be decoded.")]
    public async Task SaysWhatAValueOfAnotherTypeTakes(string body, string message)
    {
        await AssertMalformedAsync<Classification>(body, message);
    }

    [Fact]
    public async Task NamesTheValuesOfAnEnumAsTheConverterOfTheApplicationWritesThem()
    {
        var exchange = new Exchange(configureServices: services => services.Configure<JsonOptions>(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase))))
            .WithBody("application/json", """{"number":"thriller"}""");

        var exception = await Assert.ThrowsAsync<MalformedRequestException>(() => HttpApi.BodyOfAsync<Classification>(exchange.HttpContext));

        Assert.Equal("The field 'number' must be one of 'fiction', 'poetry'.", exception.Message);
    }

    // A constructor without a default value for an argument, and a required member, need their
    // value, while anything else keeps the value it has without one.
    [Theory]
    [InlineData("""{"pages":1,"isbn":"9783161484100"}""", "The field 'title' is missing.")]
    [InlineData("""{"title":"Momo","isbn":"9783161484100"}""", "The field 'pages' is missing.")]
    [InlineData("""{"title":"Momo","pages":1}""", "The field 'isbn' is missing.")]
    [InlineData("""{"title":"Momo","pages":1,"isbn":"9783161484100","publisher":"Thienemann"}""", "The field 'publisher' is unknown.")]
    [InlineData("""{"title":"Momo","TITLE":"Momo","pages":1,"isbn":"9783161484100"}""", "The field 'TITLE' occurs twice.")]
    public async Task SaysWhichFieldIsMissing(string body, string message)
    {
        await AssertMalformedAsync<Book>(body, message);
    }

    [Fact]
    public async Task NamesAMissingFieldByItsPath()
    {
        await AssertMalformedAsync<Shipment>("""{"delivery":{}}""", "The field 'delivery.address' is missing.");
    }

    [Fact]
    public async Task TakesTheDefaultValuesOfWhatIsMissing()
    {
        var book = await DecodeAsync<Book>("""{"title":"Momo","pages":304,"isbn":"9783161484100"}""");

        Assert.Equal(new Book("Momo", 304, "en") { Isbn = "9783161484100" }, book);
    }

    // The exception of a type that decodes itself is the type's own, so it is the one to say what
    // is wrong, as it is.
    [Fact]
    public async Task KeepsTheTextOfTheExceptionOfATypeThatDecodesItself()
    {
        var exception = await MalformedAsync<CatalogEntry>("""{"isbn":"42"}""");

        Assert.Equal("An ISBN has 13 digits.", exception.Message);
        Assert.Equal("An ISBN has 13 digits.", Assert.IsType<JsonException>(exception.InnerException).Message);

        var keyException = await MalformedAsync<CatalogEntry>("""{"byIsbn":{"42":1}}""");
        Assert.Equal("An ISBN has 13 digits.", keyException.Message);
    }

    // So does an exception of System.Text.Json that the type fails with, whose path points into the
    // JSON text of the type, not into the body, where it may even name another field.
    [Theory]
    [InlineData("""{"annotations":"x"}""")]
    [InlineData("""{"annotations":"{\"a\":1}"}""")]
    [InlineData("""{"price":{"amount":"x"}}""")]
    [InlineData("""{"count":1,"price":{"count":1}}""")]

    // So does a name that occurs twice in the JSON text of the type. The serializer points into
    // that text, to the end of the object that holds the name, which the whitespace before "count"
    // puts at the name of the field in the body. A reader of JSON text points nowhere, so the
    // serializer points to the value of the type, also after a dictionary that takes two names
    // that differ in case only, and a type may say so in words of its own.
    [InlineData("""{                    "count":1,"annotations":"{\"count\":\"1\",\"count\":\"2\"}"}""")]
    [InlineData("""{"ratings":"{\"a\":1,\"a\":2}"}""")]
    [InlineData("""{"byName":{"x":1,"X":2},"ratings":"{\"a\":1,\"a\":2}"}""")]
    [InlineData("""{"labels":["a","a"]}""")]

    // So does a name that occurs twice in the JSON text of the type, whose path and position lead
    // into a dictionary, a list, or an object of the body by chance, where System.Text.Json fails
    // at a value inside, whose path goes on into it, at the start, or at the end only.
    [InlineData("""{"byName":{"x":1,         "X":2},"annotations":"{\"byName\":\"1\",\"byName\":\"2\"}"}""")]
    [InlineData("""{"ranks":[1,2,3,4,5,6,7,8],"annotations":"{\"ranks\":\"1\",\"ranks\":\"2\"}"}""")]
    [InlineData("""{"shelf":{"address":"Main Street 1"},"annotations":"{\"shelf\":\"1\",\"shelf\":\"2\"}"}""")]
    public async Task KeepsTheExceptionOfATypeThatDecodesItselfWithSystemTextJson(string body)
    {
        var exception = await MalformedAsync<CatalogEntry>(body);

        Assert.Equal(Assert.IsType<JsonException>(exception.InnerException).Message, exception.Message);
    }

    [Fact]
    public async Task KeepsTheTextOfTheExceptionOfATypeThatDecodesItselfInAList()
    {
        var exception = await MalformedAsync<List<CatalogEntry>>("""[{"count":1},{"isbn":"42"}]""");

        Assert.Equal("An ISBN has 13 digits.", exception.Message);
    }

    [Fact]
    public async Task KeepsATextThatATypeThatDecodesItselfCanTellWhateverItsExceptionHolds()
    {
        var exception = await MalformedAsync<CatalogEntry>("""{"label":"x"}""");

        Assert.Equal("A label has letters only.", exception.Message);
        Assert.IsType<FormatException>(exception.InnerException?.InnerException);
    }

    // Only a JsonException says that the body does not fit. Any other exception of a type that
    // decodes itself, or a type that System.Text.Json cannot decode, is a programming error, which
    // is answered with 500.
    [Fact]
    public async Task PassesOnAnyOtherExceptionAsAProgrammingError()
    {
        var broken = await Assert.ThrowsAsync<FormatException>(() => DecodeAsync<Dictionary<string, Broken>>("""{"a":"x"}"""));
        Assert.Equal(500, HttpApi.StatusFor(broken));

        var unsupported = await Assert.ThrowsAsync<NotSupportedException>(() => DecodeAsync<Measurement>("""{"source":{}}"""));
        Assert.Equal(500, HttpApi.StatusFor(unsupported));
    }

    // An abstract type whose members depend on its discriminator cannot be created without one, so
    // the discriminator is missing, which System.Text.Json says with an exception that is no
    // JsonException.
    [Fact]
    public async Task SaysThatTheDiscriminatorOfAnAbstractTypeIsMissing()
    {
        await AssertMalformedAsync<Edition>("""{"pages":1}""", "The field 'kind' is missing.");
        await AssertMalformedAsync<Edition>("{}", "The field 'kind' is missing.");
        await AssertMalformedAsync<Edition>("""{"KIND":"paperback","pages":1}""", "The field 'kind' is missing.");
        await AssertMalformedAsync<Release>("""{"edition":{"pages":1}}""", "The field 'edition.kind' is missing.");
        await AssertMalformedAsync<List<Edition>>("""[{"kind":"paperback","pages":1},{"pages":2}]""", "The field '1.kind' is missing.");

        var exception = await MalformedAsync<Edition>("{}");
        Assert.Equal(400, HttpApi.StatusFor(exception));
    }

    // The members of an object have no order in JSON, and a caller may sort them, so the
    // discriminator may come anywhere in its object, while System.Text.Json takes it only first.
    [Fact]
    public async Task TakesTheDiscriminatorAnywhereInItsObject()
    {
        Assert.Equal(new Paperback { Pages = 1 }, await DecodeAsync<Edition>("""{"pages":1,"kind":"paperback"}"""));
        Assert.Equal(
            new Release { Count = 2, Edition = new Paperback { Pages = 1 } },
            await DecodeAsync<Release>("""{"edition":{"pages":1,"kind":"paperback"},"count":2}"""));
    }

    // Such a discriminator is missing where its object is, so an earlier failure comes first.
    [Theory]
    [InlineData("""{"count":"x","edition":{"pages":1}}""", "The field 'count' must be a number.")]
    [InlineData("""{"edition":{"pages":1},"count":"x"}""", "The field 'edition.kind' is missing.")]
    public async Task SaysThatTheDiscriminatorIsMissingInTheOrderOfTheBody(string body, string message)
    {
        await AssertMalformedAsync<Release>(body, message);
    }

    [Fact]
    public async Task SaysThatAValueCannotBeDecodedWhereItHasNoWordsOfItsOwn()
    {
        await AssertMalformedAsync<Edition>("""{"kind":"hardcover","pages":1}""", "The body cannot be decoded.");
        await AssertMalformedAsync<Edition>("""{"kind":"paperback","pages":"x"}""", "The field 'pages' cannot be decoded.");
        await AssertMalformedAsync<Edition>("""{"pages":"x","kind":"paperback"}""", "The field 'pages' cannot be decoded.");
        await AssertMalformedAsync<Release>("""{"edition":{"pages":"x","kind":"paperback"}}""", "The field 'edition.pages' cannot be decoded.");
    }

    [Fact]
    public async Task NamesAValueByTheNamesInItsPathEvenIfTheyHoldADotOrAreEmpty()
    {
        await AssertMalformedAsync<Dotted>("""{"shelf.row":true}""", "The field 'shelf.row' must be a number.");
        await AssertMalformedAsync<Collision>("""{"shelf.row":1}""", "The field 'shelf.row' must be a boolean.");
        await AssertMalformedAsync<Dictionary<string, long>>("""{"a/b":"x"}""", "The field 'a/b' must be a number.");
        await AssertMalformedAsync<Dictionary<string, long>>("""{"a~b":"x"}""", "The field 'a~b' must be a number.");
        await AssertMalformedAsync<Dictionary<string, long>>("""{"a['b']":"x"}""", "The field 'a[\\'b\\']' must be a number.");
        await AssertMalformedAsync<Dictionary<string, long>>("""{"":"x"}""", "The field '' must be a number.");
        await AssertMalformedAsync<Dictionary<string, Dictionary<string, long>>>("""{"":{"":"x"}}""", "The field '.' must be a number.");
        await AssertMalformedAsync<Dictionary<string, Dictionary<long, long>>>("""{"":{"x":1}}""", "The keys of the field '' must be numbers.");
        await AssertMalformedAsync<Dictionary<string, DateTimeOffset>>("""{"":"x"}""", $"The field '' must be a time such as {ExampleTime}.");
        await AssertMalformedAsync<Dictionary<string, Dictionary<DateTimeOffset, long>>>("""{"":{"x":1}}""", $"The keys of the field '' must be times such as {ExampleTime}.");
    }

    // As of .NET 11, System.Text.Json escapes a backslash in a name in its path, as it does a quote,
    // and before it writes both as they are, so the kit finds the name in either path.
    [Fact]
    public async Task NamesAValueByTheNamesInItsPathEvenIfTheyHoldABackslash()
    {
        await AssertMalformedAsync<Dictionary<string, long>>("""{"a\\b":"x"}""", """The field 'a\\b' must be a number.""");
        await AssertMalformedAsync<Dictionary<string, long>>("""{"a\\":"x"}""", """The field 'a\\' must be a number.""");
        await AssertMalformedAsync<Dictionary<string, long>>("""{"a\\'b":"x"}""", """The field 'a\\\'b' must be a number.""");
        await AssertMalformedAsync<Dictionary<string, Dictionary<string, long>>>("""{"a\\b":{"c\\d":"x"}}""", """The field 'a\\b.c\\d' must be a number.""");
        await AssertMalformedAsync<Dictionary<string, Dictionary<long, long>>>("""{"a\\b":{"x":1}}""", """The keys of the field 'a\\b' must be numbers.""");
    }

    // Another parser might read on, and use the second value instead of the first.
    [Theory]
    [InlineData("""{"customerId":"42"} {"customerId":"43"}""")]
    [InlineData("""{"customerId":"42"}{"customerId":"43"}""")]
    [InlineData("""{"customerId":"42"} garbage""")]
    [InlineData("""{"customerId":"42"}]""")]
    [InlineData("""{"customerId":"42"} {""")]
    [InlineData("""{"quantity":"three"} garbage""")]
    [InlineData("""{"quantiy":3} garbage""")]
    [InlineData("""{"customerId":"42","CUSTOMERID":"43"} garbage""")]
    public async Task RejectsAnythingButWhitespaceAfterTheValue(string body)
    {
        await AssertMalformedAsync<PreviewRequest>(body, "The body holds data after the JSON value.");
    }

    [Fact]
    public async Task AcceptsWhitespaceAfterTheValue()
    {
        var preview = await DecodeAsync<PreviewRequest>("""{"customerId":"42"}""" + " \t\r\n");

        Assert.Equal(new PreviewRequest { CustomerId = "42" }, preview);
    }

    // Parsers disagree on which value counts, so a filter in front of the application might check
    // another value than the one it uses.
    [Theory]
    [InlineData("""{"customerId":"42","customerId":"43"}""", "customerId")]
    [InlineData("""{"delivery":{"address":"a","address":"b"}}""", "address")]
    [InlineData("""{"items":[{"bookId":"1"},{"bookId":"2","bookId":"3"}]}""", "bookId")]
    [InlineData("""{"customerId":"42","customer""" + "\\" + """u0049d":"43"}""", "customerId")]
    [InlineData("""{"customerId":"42","CUSTOMERID":"43"}""", "CUSTOMERID")]
    [InlineData("""{"customerId":"42","CUSTOMERID":"43"}""" + " \n", "CUSTOMERID")]
    [InlineData("""{"a/b":1,"a/b":2}""", "a/b")]
    [InlineData("""{"extra":{"a":1,"a":2}}""", "a")]

    // A name in another case falls on the same member as an earlier name of its object, wherever
    // that object is.
    [InlineData("""{"delivery":{"address":"a","ADDRESS":"b"}}""", "ADDRESS")]
    [InlineData("""{"quantity":1,"delivery":{"address":"a"},"QUANTITY":2}""", "QUANTITY")]
    [InlineData("""{"byWarehouse":{"north":{"address":"a","ADDRESS":"b"}}}""", "ADDRESS")]

    // A name that occurs twice comes before anything that only decoding finds, wherever it is.
    [InlineData("""{"quantity":"three","QUANTITY":"four"}""", "QUANTITY")]
    [InlineData("""{"quantity":1e400,"Quantity":1}""", "Quantity")]
    [InlineData("""{"quantiy":3,"quantity":1,"QUANTITY":2}""", "QUANTITY")]
    [InlineData("""{"items":[{"bookId":1,"BOOKID":"2"}]}""", "BOOKID")]
    [InlineData("""{"quantity":"three","QUANTIT""" + "\\" + """u0059":4}""", "QUANTITY")]
    public async Task RejectsANameThatOccursTwice(string body, string name)
    {
        await AssertMalformedAsync<PreviewRequest>(body, $"The field '{name}' occurs twice.");
    }

    [Theory]
    [InlineData("""{"isbn":"42","ISBN":"9783161484100"}""", "ISBN")]
    [InlineData("""{"annotations":"{\"a\":\"1\",\"a\":\"2\"}","count":1,"COUNT":2}""", "COUNT")]
    public async Task RejectsANameThatOccursTwiceBeforeTheExceptionOfATypeThatDecodesItself(string body, string name)
    {
        await AssertMalformedAsync<CatalogEntry>(body, $"The field '{name}' occurs twice.");
    }

    [Fact]
    public async Task RejectsANameThatOccursTwiceBeforeATimeThatDoesNotParse()
    {
        await AssertMalformedAsync<Loan>("""{"dueOn":"x","count":1,"COUNT":2}""", "The field 'COUNT' occurs twice.");
    }

    // The keys of a dictionary are different names, even if they differ in case only, and so are
    // the names of an object whose members the kit cannot tell, such as one inside a value of any
    // type, or of a type that decodes itself, and the names of different objects, while the same
    // name is the same name everywhere.
    [Fact]
    public async Task TakesNamesThatDifferInCaseOnlyWhereTheyDoNotFallOnTheSameMember()
    {
        var byName = await DecodeAsync<Dictionary<string, int>>("""{"x":1,"X":2}""");
        Assert.Equal(2, byName.Count);

        var element = await DecodeAsync<JsonElement>("""{"x":1,"X":2}""");
        Assert.Equal(2, element.EnumerateObject().Count());

        var nested = await DecodeAsync<JsonElement>("""{"a":{"count":1,"COUNT":2}}""");
        Assert.Equal(2, nested.GetProperty("a").EnumerateObject().Count());

        await DecodeAsync<Ledger>("""{"count":1,"COUNT":2}""");
        await DecodeAsync<Ledger>("""{"entry":{"count":1,"COUNT":2}}""");

        var preview = await DecodeAsync<PreviewRequest>("""{"items":[{"bookId":"1"},{"BOOKID":"2"}]}""");
        Assert.Equal(["1", "2"], preview.Items?.Select(item => item.BookId));

        await AssertMalformedAsync<Dictionary<string, int>>("""{"x":1,"x":2}""", "The field 'x' occurs twice.");
        await AssertMalformedAsync<JsonElement>("""{"a":{"x":1,"x":2}}""", "The field 'x' occurs twice.");
    }

    [Fact]
    public async Task StillMatchesNamesRegardlessOfCase()
    {
        var preview = await DecodeAsync<PreviewRequest>("""{"CUSTOMERID":"42","Quantity":3,"delivery":{"ADDRESS":"Main Street 1"}}""");

        Assert.Equal("42", preview.CustomerId);
        Assert.Equal(3, preview.Quantity);
        Assert.Equal(new DeliveryOption { Address = "Main Street 1" }, preview.Delivery);
    }

    // The names match by the rules of the application, which may match them by their case.
    [Fact]
    public async Task MatchesNamesByTheRulesOfTheApplication()
    {
        var exchange = new Exchange(configureServices: services => services.Configure<JsonOptions>(options => options.SerializerOptions.PropertyNameCaseInsensitive = false))
            .WithBody("application/json", """{"customerId":"42","CUSTOMERID":"43"}""");

        var exception = await Assert.ThrowsAsync<MalformedRequestException>(() => HttpApi.BodyOfAsync<PreviewRequest>(exchange.HttpContext));

        Assert.Equal("The field 'CUSTOMERID' is unknown.", exception.Message);
    }

    // The application may read numbers from strings, as the defaults of ASP.NET Core do, but the
    // kit does not, as Go does not.
    [Fact]
    public async Task ReadsNumbersOnlyAsNumbersWhateverTheApplicationSays()
    {
        var exchange = new Exchange(configureServices: services => services.Configure<JsonOptions>(options => options.SerializerOptions.NumberHandling = JsonNumberHandling.AllowReadingFromString))
            .WithBody("application/json", """{"quantity":"3"}""");

        var exception = await Assert.ThrowsAsync<MalformedRequestException>(() => HttpApi.BodyOfAsync<PreviewRequest>(exchange.HttpContext));

        Assert.Equal("The field 'quantity' must be a number.", exception.Message);
    }

    // An application that takes unknown members on purpose, with JsonExtensionData, gets them.
    [Fact]
    public async Task HandsUnknownMembersToTheExtensionDataOfAType()
    {
        var extensible = await DecodeAsync<Extensible>("""{"count":1,"note":"hello"}""");

        Assert.Equal(1, extensible.Count);
        Assert.Equal("hello", extensible.Rest?["note"].GetString());
    }

    // Nesting deeper than the JSON options of the application allow is no JSON that the kit reads.
    [Fact]
    public async Task RefusesABodyNestedDeeperThanAllowed()
    {
        var body = new StringBuilder();
        body.Append(string.Concat(Enumerable.Repeat("[", 65)));
        body.Append(string.Concat(Enumerable.Repeat("]", 65)));

        await AssertMalformedAsync<JsonElement>(body.ToString(), "The body is not valid JSON.");
    }

    [Theory]
    [InlineData("""{"quantity":"three"}""", "$.quantity")]
    [InlineData("""{"quantiy":3}""", "$.quantiy")]
    [InlineData("""{"quantity":1e400}""", "$.quantity")]
    [InlineData("""{"quantity":1.5}""", "$.quantity")]
    [InlineData("[]", "$")]

    // A name that occurs twice is found by the kit, not by System.Text.Json, and points to the
    // second name, also in another case, and also after a value of the wrong kind.
    [InlineData("""{"quantity":"three","quantity":"four"}""", "$.quantity")]
    [InlineData("""{"customerId":"42","CUSTOMERID":"43"}""", "$.CUSTOMERID")]
    [InlineData("""{"quantity":"three","QUANTITY":"four"}""", "$.QUANTITY")]
    [InlineData("""{"delivery":{"address":"a","address":"b"}}""", "$.delivery.address")]
    [InlineData("""{"items":[{"bookId":"1"},{"bookId":"2","BOOKID":"3"}]}""", "$.items[1].BOOKID")]
    public async Task KeepsTheExceptionOfDecodingInspectable(string body, string path)
    {
        var exception = await MalformedAsync<PreviewRequest>(body);

        Assert.Equal(path, Assert.IsType<JsonException>(exception.InnerException).Path);
    }

    // The kit finds some failures itself, which System.Text.Json reports otherwise or not at all,
    // and keeps them inspectable as any other, with an exception of System.Text.Json that says the
    // same, and points to where the failure is: to the second of two names, or to the value.
    [Theory]
    [InlineData("a name that occurs twice", "$.quantity", 1, 2)]
    [InlineData("a name that occurs twice in another case", "$.CUSTOMERID", 1, 0)]
    [InlineData("a number out of range", "$.weight", 1, 12)]
    [InlineData("an item of null", "$.titles[1]", 1, 1)]
    [InlineData("a missing discriminator", "$.edition", 1, 2)]
    public async Task KeepsAFailureThatTheKitFindsItselfInspectableWhereItIs(string failure, string path, long lineNumber, long bytePositionInLine)
    {
        var exception = await (failure switch
        {
            "a name that occurs twice" => MalformedAsync<PreviewRequest>("{\"quantity\":1,\n  \"quantity\":2}"),
            "a name that occurs twice in another case" => MalformedAsync<PreviewRequest>("{\"customerId\":\"42\",\n\"CUSTOMERID\":\"43\"}"),
            "a number out of range" => MalformedAsync<StockLevel>("{\n  \"weight\": 1e40}"),
            "an item of null" => MalformedAsync<ReadingList>("{\"titles\":[\"Momo\",\n null]}"),
            "a missing discriminator" => MalformedAsync<Release>("{\"edition\":\n  {\"pages\":1}}"),
            _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, "The failure is unknown."),
        });

        var inner = Assert.IsType<JsonException>(exception.InnerException);
        Assert.Equal(exception.Message, inner.Message);
        Assert.Equal(path, inner.Path);
        Assert.Equal(lineNumber, inner.LineNumber);
        Assert.Equal(bytePositionInLine, inner.BytePositionInLine);
    }

    // System.Text.Json escapes some characters of a name in brackets as of .NET 11 only, so the
    // path of a failure that the kit finds is compared with the one of a failure that
    // System.Text.Json reports itself at the same name.
    [Theory]
    [InlineData("a/b")]
    [InlineData("a'b")]
    [InlineData("a\\b")]
    [InlineData("a.b")]
    [InlineData("")]
    public async Task WritesThePathOfAFailureThatTheKitFindsItselfAsSystemTextJsonDoes(string name)
    {
        var encodedName = JsonSerializer.Serialize(name);

        var ofTheKit = await MalformedAsync<Dictionary<string, long>>($"{{{encodedName}:1,{encodedName}:2}}");
        var ofSystemTextJson = await MalformedAsync<Dictionary<string, long>>($"{{{encodedName}:\"x\"}}");

        Assert.Equal(Assert.IsType<JsonException>(ofSystemTextJson.InnerException).Path, Assert.IsType<JsonException>(ofTheKit.InnerException).Path);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("""{"customerId":"42"} garbage""")]
    public async Task KeepsTheExceptionOfReadingInvalidJsonInspectable(string body)
    {
        var exception = await MalformedAsync<PreviewRequest>(body);

        Assert.IsAssignableFrom<JsonException>(exception.InnerException);
    }

    [Theory]
    [InlineData("application/json", """{"customerId":"42"}""", 200, null)]
    [InlineData("text/plain", """{"customerId":"42"}""", 415, "The media type 'text/plain' is not application/json.")]
    [InlineData("application/json", """{"name":"42"}""", 400, "The field 'name' is unknown.")]
    [InlineData("application/json", """{"quantity":"three"}""", 400, "The field 'quantity' must be a number.")]
    [InlineData("application/json", """{"customerId":"42"} {"customerId":"43"}""", 400, "The body holds data after the JSON value.")]
    [InlineData("application/json", """{"customerId":"42","customerId":"43"}""", 400, "The field 'customerId' occurs twice.")]
    [InlineData("application/json", "not json", 400, "The body is not valid JSON.")]
    [InlineData("application/json", "", 400, "The body is empty.")]
    [InlineData("application/json", """{"quantity":1e400}""", 400, "The field 'quantity' is out of range.")]
    public async Task AnswersWithTheStatusesOfACommand(string contentType, string body, int status, string? message)
    {
        var exchange = new Exchange().WithBody(contentType, body);

        try
        {
            await HttpApi.BodyOfAsync<PreviewRequest>(exchange.HttpContext);
            exchange.HttpContext.Response.StatusCode = 200;
        }
        catch (Exception exception)
        {
            await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);
        }

        Assert.Equal(status, exchange.Status);
        if (message is not null)
        {
            Assert.Equal(message, exchange.Message);
        }
    }

    [Fact]
    public async Task AnswersABodyTooLargeWithTheStatusOfACommand()
    {
        var exchange = new Exchange().WithBody("application/json", new string(' ', HttpApi.MaxRequestBody + 1));

        var exception = await Assert.ThrowsAsync<RequestTooLargeException>(() => HttpApi.BodyOfAsync<PreviewRequest>(exchange.HttpContext));
        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(413, exchange.Status);
        Assert.Equal("The request body is too large, since at most 1048576 bytes are read.", exchange.Message);
    }

    // An application that generates its metadata at compile time, for Native AOT, gets the same
    // words.
    [Fact]
    public async Task SaysTheSameWithMetadataThatIsGeneratedAtCompileTime()
    {
        foreach (var (body, message) in new[]
        {
            ("""{"quantiy":3}""", "The field 'quantiy' is unknown."),
            ("""{"quantity":"three"}""", "The field 'quantity' must be a number."),
            ("""{"quantity":1e400}""", "The field 'quantity' is out of range."),
            ("""{"customerId":"42","CUSTOMERID":"43"}""", "The field 'CUSTOMERID' occurs twice."),
            ("""{"items":[null]}""", "The field 'items.0' must be an object."),
        })
        {
            var exchange = new Exchange(configureServices: services => services.Configure<JsonOptions>(options => options.SerializerOptions.TypeInfoResolver = GeneratedJsonContext.Default))
                .WithBody("application/json", body);

            var exception = await Assert.ThrowsAsync<MalformedRequestException>(() => HttpApi.BodyOfAsync<PreviewRequest>(exchange.HttpContext));

            Assert.Equal(message, exception.Message);
        }
    }

    [Fact]
    public async Task FormatsNumbersInvariantly()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");

        try
        {
            await AssertMalformedAsync<StockLevel>("""{"count":1.5}""", "The field 'count' must be an integer.");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PreviewRequest))]
internal sealed partial class GeneratedJsonContext : JsonSerializerContext;
