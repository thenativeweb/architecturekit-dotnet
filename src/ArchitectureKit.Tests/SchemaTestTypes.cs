using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ArchitectureKit.Tests;

// Country constrains a string with a schema of its own, and is written as that string by a
// converter of its own.
[JsonConverter(typeof(CountryConverter))]
internal sealed class Country(string code) : IDescribesSchema
{
    public string Code { get; } = code;

    public static JsonObject Schema => new()
    {
        ["type"] = "string",
        ["pattern"] = "^[A-Z]{2}$",
    };
}

internal sealed class CountryConverter : JsonConverter<Country>
{
    public override Country Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(reader.GetString() ?? "");

    public override void Write(Utf8JsonWriter writer, Country value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Code);
}

// Secret is written by a converter of its own, without a schema of its own.
[JsonConverter(typeof(SecretConverter))]
internal sealed class Secret
{
}

internal sealed class SecretConverter : JsonConverter<Secret>
{
    public override Secret Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new();

    public override void Write(Utf8JsonWriter writer, Secret value, JsonSerializerOptions options) =>
        writer.WriteStringValue("***");
}

// Unwritable has a schema of its own, but is written by a converter of its own that fails, as a
// converter of an application may.
[JsonConverter(typeof(UnwritableConverter))]
internal sealed class Unwritable : IDescribesSchema
{
    public static JsonObject Schema => new() { ["type"] = "string" };
}

internal sealed class UnwritableConverter : JsonConverter<Unwritable>
{
    public const string Refusal = "Refusing to be written.";

    public override Unwritable Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new();

    public override void Write(Utf8JsonWriter writer, Unwritable value, JsonSerializerOptions options) =>
        throw new InvalidOperationException(Refusal);
}

// Money describes itself with a schema of its own, which the classes deriving from it inherit,
// although it describes Money alone.
internal class Money : IDescribesSchema
{
    public decimal Amount { get; init; }

    public static JsonObject Schema => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["properties"] = new JsonObject { ["amount"] = new JsonObject { ["type"] = "number", ["minimum"] = 0 } },
        ["required"] = new JsonArray("amount"),
    };
}

internal class FeePaid : Money
{
    public string Reason { get; init; } = "";
}

internal sealed class LateFeePaid : FeePaid
{
    public int DaysLate { get; init; }
}

internal sealed class Priced<TValue> : Money
{
    public TValue? Value { get; init; }
}

// FeePaidWithSchema implements the schema again, so that it uses its own one rather than the one
// it inherits from Money.
internal sealed class FeePaidWithSchema : Money, IDescribesSchema
{
    public string Reason { get; init; } = "";

    static JsonObject IDescribesSchema.Schema => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["properties"] = new JsonObject
        {
            ["amount"] = new JsonObject { ["type"] = "number" },
            ["reason"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
        },
        ["required"] = new JsonArray("amount", "reason"),
    };
}

internal class Labeled<TValue> : IDescribesSchema
{
    public TValue? Value { get; init; }

    public static JsonObject Schema => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["properties"] = new JsonObject { ["value"] = new JsonObject() },
        ["required"] = new JsonArray("value"),
    };
}

internal sealed class LabeledNote : Labeled<int>
{
    public string Note { get; init; } = "";
}

internal sealed class Chain
{
    public Chain? Next { get; init; }
}

internal sealed class Address
{
    public string City { get; init; } = "";
}
