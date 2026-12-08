using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Xunit;
using static ArchitectureKit.Tests.QueryRoutes;
using static ArchitectureKit.Tests.TestRequests;

namespace ArchitectureKit.Tests;

// The answers to queries are encoded as the serializer of the application encodes them, as the
// other languages of the kit encode theirs as their own serializers do, and a result that it
// cannot encode is a mistake of the application.
public class AnswerEncodingTests
{
    public static TheoryData<string> ValuesThatCanBeEncoded =>
    [
        "nothing",
        "HTML",
        "line separators",
        "invalid text",
        "control characters",
        "quotes",
        "text beyond ASCII",
        "integers",
        "floating-point numbers",
        "booleans",
        "an empty list",
        "an empty dictionary",
        "keys out of order",
        "integer keys",
        "HTML keys",
        "nested values of any type",
        "empty bytes",
        "bytes",
        "bytes in a list",
        "an array",
        "a time with an offset",
        "a time in UTC",
        "the zero time",
        "a duration",
        "a decimal",
        "a JSON element",
        "a value that encodes itself",
        "a large integer",
        "a number as a string",
        "names of their own and members left out",
        "a member left out when null",
    ];

    [Theory]
    [MemberData(nameof(ValuesThatCanBeEncoded))]
    public async Task EncodesTheResultAsTheSerializerOfTheApplicationDoes(string value)
    {
        var result = EncodableValueOf(value);
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/values", ToListNotes, Answering(result)));

        using var response = await SendAsync(application, "QUERY", "/values", headers: AsGolo);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.ToString());
        Assert.Equal(JsonOf(application, result), await BodyOf(response));
    }

    public static TheoryData<string> ValuesThatCannotBeEncoded =>
    [
        "not a number",
        "infinity",
        "a function",
        "a value that encodes to no JSON",
        "a value whose encoding fails with a status",
        "a value that holds itself",
    ];

    [Theory]
    [MemberData(nameof(ValuesThatCannotBeEncoded))]
    public async Task AnswersAResultThatCannotBeEncodedWithAnInternalFailure(string value)
    {
        var result = UnencodableValueOf(value);
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/values", ToListNotes, Answering(result)));

        using var response = await SendAsync(application, "QUERY", "/values", headers: AsGolo);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("no-store", CacheControlOf(response));
        Assert.Equal(MessageOf(application, InternalText), await BodyOf(response));
        var log = Assert.Single(Logs(application));
        Assert.Equal(100, log.Id.Id);
        Assert.Equal("The result could not be encoded.", log.Exception?.Message);
    }

    // Collections that are null stay null at every depth, rather than becoming empty ones, as the
    // serializer of the application encodes them.
    [Theory]
    [InlineData("Q")]
    [InlineData("R")]
    [InlineData("A")]
    public async Task KeepsCollectionsThatAreNullAsTheyAre(string kind)
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/shelves", ToListNotes, Answering(EmptyShelves), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/shelves", headers: AsGolo);

        Assert.Equal(JsonOf(application, EmptyShelves), await BodyOf(response));
        Assert.Contains("null", await BodyOf(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task KeepsCollectionsThatAreNullAsTheyAreInAHandlerOfItsOwn()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapMethods("/shelves", [HttpMethods.Query], async (HttpContext httpContext) =>
            {
                var shelves = await HttpApi.AskAsync(httpContext, ToListNotes, Answering(EmptyShelves));
                await HttpApi.RespondResultAsync(httpContext, shelves);
            }));

        using var response = await SendAsync(application, "QUERY", "/shelves", headers: AsGolo);

        Assert.Equal(JsonOf(application, EmptyShelves), await BodyOf(response));
    }

    private static readonly Shelf EmptyShelves = new("top", BookIds: null, Labels: null, Children: [new Shelf("inner", BookIds: [], Labels: null, Children: null)]);

    private static object? EncodableValueOf(string value) => value switch
    {
        "nothing" => null,
        "HTML" => "<b>Tom & Jerry</b>",
        "line separators" => $"a{(char)0x2028}b{(char)0x2029}c",

        // A lone surrogate is no character, as invalid UTF-8 is none in Go.
        "invalid text" => $"a{(char)0xD800}b",
        "control characters" => $"{(char)0x01}{(char)0x1F}\t\n",
        "quotes" => "\"single' \\back\\",
        "text beyond ASCII" => $"Gr{(char)0xFC}{(char)0xDF}e {char.ConvertFromUtf32(0x1F389)}",
        "integers" => new[] { long.MinValue, 0L, long.MaxValue },
        "floating-point numbers" => new[] { 0.1, -1e300, double.Epsilon },
        "booleans" => new[] { true, false },
        "an empty list" => new List<string>(),
        "an empty dictionary" => new Dictionary<string, int>(),
        "keys out of order" => new Dictionary<string, int> { ["b"] = 1, ["a"] = 2 },
        "integer keys" => new Dictionary<int, string> { [2] = "b", [1] = "a" },
        "HTML keys" => new Dictionary<string, int> { ["<a&b>"] = 1 },
        "nested values of any type" => new Dictionary<string, object?> { ["values"] = new object?[] { 1, "a", null, new Dictionary<string, object> { ["isNested"] = true } } },
        "empty bytes" => Array.Empty<byte>(),
        "bytes" => new byte[] { 0, 1, 254, 255 },
        "bytes in a list" => new List<byte[]> { new byte[] { 1, 2 } },
        "an array" => new[] { 1, 2, 3 },
        "a time with an offset" => new DateTimeOffset(2026, 12, 7, 13, 14, 15, TimeSpan.FromHours(1)),
        "a time in UTC" => new DateTime(2026, 12, 7, 13, 14, 15, DateTimeKind.Utc),
        "the zero time" => default(DateTime),
        "a duration" => TimeSpan.FromMinutes(90),
        "a decimal" => 1.10m,
        "a JSON element" => ElementOf("""{"a":[1,2.50,"three"]}"""),
        "a value that encodes itself" => new EncodesItself(),
        "a large integer" => Int128.MaxValue,
        "a number as a string" => new WithNumberAsString(42),
        "names of their own and members left out" => new Renamed("Jane", "secret"),
        "a member left out when null" => new LeftOutWhenNull(null),
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "The value is unknown."),
    };

    private static object UnencodableValueOf(string value)
    {
        switch (value)
        {
            case "not a number":
                return new[] { double.NaN };
            case "infinity":
                return new[] { double.PositiveInfinity };
            case "a function":
                return new WithCallback(() => { });
            case "a value that encodes to no JSON":
                return new EncodesToNoJson();
            case "a value whose encoding fails with a status":
                return new FailsWithAStatus();
            case "a value that holds itself":
                var shelf = new Dictionary<string, object>();
                shelf["self"] = shelf;

                return shelf;
            default:
                throw new ArgumentOutOfRangeException(nameof(value), value, "The value is unknown.");
        }
    }

    private static JsonElement ElementOf(string json)
    {
        using var document = JsonDocument.Parse(json);

        return document.RootElement.Clone();
    }

    public sealed record Shelf(string Name, List<string>? BookIds, Dictionary<string, string>? Labels, List<Shelf>? Children);

    public sealed record WithNumberAsString([property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] int Count);

    public sealed record Renamed([property: JsonPropertyName("full_name")] string Name, [property: JsonIgnore] string Secret);

    public sealed record LeftOutWhenNull([property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note);

    public sealed record WithCallback(Action Callback);

    [JsonConverter(typeof(EncodesItselfConverter))]
    public sealed class EncodesItself;

    [JsonConverter(typeof(EncodesToNoJsonConverter))]
    public sealed class EncodesToNoJson;

    [JsonConverter(typeof(FailsWithAStatusConverter))]
    public sealed class FailsWithAStatus;

    private sealed class EncodesItselfConverter : JsonConverter<EncodesItself>
    {
        public override EncodesItself Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, EncodesItself value, JsonSerializerOptions options) =>
            writer.WriteStringValue("itself");
    }

    private sealed class EncodesToNoJsonConverter : JsonConverter<EncodesToNoJson>
    {
        public override EncodesToNoJson Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, EncodesToNoJson value, JsonSerializerOptions options)
        {
        }
    }

    private sealed class FailsWithAStatusConverter : JsonConverter<FailsWithAStatus>
    {
        public override FailsWithAStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, FailsWithAStatus value, JsonSerializerOptions options) =>
            throw new NotFoundException("The cover is unknown.");
    }
}
