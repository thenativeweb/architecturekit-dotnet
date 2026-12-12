using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Xunit;

namespace ArchitectureKit.Tests;

public class SchemaRefusalsTests
{
    [Fact]
    public void RefusesARecursiveTypeAndPointsToAnOwnSchema()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<Chain>);

        Assert.Equal(
            "The schema of 'ArchitectureKit.Tests.Chain' cannot be derived, since its property 'next' uses the type " +
            "'ArchitectureKit.Tests.Chain', which is recursive. Give 'ArchitectureKit.Tests.Chain' its own schema by " +
            "implementing 'ArchitectureKit.IDescribesSchema'.",
            exception.Message);
    }

    [Fact]
    public void RefusesTypesThatAreRecursiveThroughEachOther()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<Author>);

        Assert.Contains("its property 'books.author' uses the type 'ArchitectureKit.Tests.SchemaRefusalsTests.Author', which is recursive.", exception.Message);
    }

    [Fact]
    public void DerivesATypeAgainAfterARecursiveOneWasRefused()
    {
        Assert.Throws<InvalidOperationException>(Schemas.Derive<Chain>);

        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"city": {"type": "string"}}, "required": ["city"]}
            """, Schemas.Derive<Address>());
    }

    [Fact]
    public void RefusesATypeWithAConverterOfItsOwnWithoutAnOwnSchema()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<HasSecret>);

        Assert.Equal(
            "The schema of 'ArchitectureKit.Tests.SchemaRefusalsTests.HasSecret' cannot be derived, since its property " +
            "'secret' uses the type 'ArchitectureKit.Tests.Secret', which is written by a converter of its own. Give " +
            "'ArchitectureKit.Tests.Secret' its own schema by implementing 'ArchitectureKit.IDescribesSchema'.",
            exception.Message);
    }

    [Fact]
    public void RefusesAPropertyWithAConverterOfItsOwn()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<HasConvertedProperty>);

        Assert.Equal(
            "The schema of 'ArchitectureKit.Tests.SchemaRefusalsTests.HasConvertedProperty' cannot be derived, since " +
            "its property 'code' is written by a converter of its own. Put the converter on the type of the property " +
            "instead, and give that type its own schema by implementing 'ArchitectureKit.IDescribesSchema'.",
            exception.Message);
    }

    [Fact]
    public void RefusesADateTimeAndPointsToADateTimeOffset()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<HasDateTime>);

        Assert.Equal(
            "The schema of 'ArchitectureKit.Tests.SchemaRefusalsTests.HasDateTime' cannot be derived, since its " +
            "property 'at' uses the type 'System.DateTime', which may be written without an offset. Use " +
            "'System.DateTimeOffset' instead.",
            exception.Message);
    }

    [Fact]
    public void RefusesADateTimeWhereverItAppears()
    {
        Assert.Contains("'until' uses the type 'System.DateTime'",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasNullableDateTime>).Message);
        Assert.Contains("'dates' uses the type 'System.DateTime'",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasDateTimes>).Message);
        Assert.Contains("'byDate' uses the type 'System.Collections.Generic.Dictionary<System.DateTime, System.Int32>', which has keys of the type 'System.DateTime', which may be written without an offset. Use 'System.DateTimeOffset' instead.",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasDateTimeKeys>).Message);
    }

    [Fact]
    public void RefusesKeysThatCannotBeWrittenAsPropertyNames()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<HasAddressKeys>);

        Assert.Contains(
            "its property 'byAddress' uses the type 'System.Collections.Generic.Dictionary<ArchitectureKit.Tests.Address, System.Int32>', " +
            "which has keys of the type 'ArchitectureKit.Tests.Address', which are not supported.",
            exception.Message);
    }

    [Fact]
    public void RefusesAPolymorphicType()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<HasShape>);

        Assert.Contains("its property 'shape' uses the type 'ArchitectureKit.Tests.SchemaRefusalsTests.Shape', which is polymorphic.", exception.Message);
    }

    [Fact]
    public void RefusesATypeWithExtensionData()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<WithExtensionData>);

        Assert.Contains("since 'ArchitectureKit.Tests.SchemaRefusalsTests.WithExtensionData' has a property for extension data.", exception.Message);
    }

    [Fact]
    public void RefusesAnInterfaceAndAnAbstractClass()
    {
        Assert.Contains("its property 'shape' uses the type 'ArchitectureKit.Tests.SchemaRefusalsTests.IShape', which is an interface. Use a concrete type instead.",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasInterface>).Message);
        Assert.Contains("its property 'shape' uses the type 'ArchitectureKit.Tests.SchemaRefusalsTests.AbstractShape', which is abstract. Use a concrete type instead.",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasAbstractClass>).Message);
    }

    [Fact]
    public void RefusesATypeThatIsNotSupported()
    {
        Assert.Contains("its property 'large' uses the type 'System.Int128', which is not supported. Use a supported type, or a type with its own schema, instead.",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasInt128>).Message);
        Assert.Contains("its property 'callback' uses the type 'System.Action', which is not supported.",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasDelegate>).Message);
    }

    // System.Text.Json writes neither fields nor the items of a value tuple, so a type that keeps
    // its data in fields would be written as {}, and its schema would allow nothing else.
    [Fact]
    public void RefusesATypeThatKeepsItsDataInFields()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<HasPrice>);

        Assert.Equal(
            "The schema of 'ArchitectureKit.Tests.SchemaRefusalsTests.HasPrice' cannot be derived, since its property 'price' uses the type " +
            "'ArchitectureKit.Tests.SchemaRefusalsTests.Price', which keeps its data in fields, which are not written. Use properties " +
            "instead, or mark the fields with [JsonInclude].",
            exception.Message);
        Assert.Contains("its property 'position' uses the type 'System.Numerics.Vector3', which keeps its data in fields, which are not written.",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasPosition>).Message);
        Assert.Contains("its property 'isbn' uses the type 'ArchitectureKit.Tests.SchemaRefusalsTests.Isbn', which keeps its data in fields, which are not written.",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasIsbn>).Message);
    }

    [Fact]
    public void RefusesAValueTuple()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<HasDimensions>);

        Assert.Equal(
            "The schema of 'ArchitectureKit.Tests.SchemaRefusalsTests.HasDimensions' cannot be derived, since its property 'dimensions' uses " +
            "the type 'System.ValueTuple<System.Int32, System.Int32>', which is a value tuple, whose items are not written. Use a record instead.",
            exception.Message);
    }

    // Only a type whose data would be lost is refused, so a type whose fields are written, or that
    // has fields next to the properties that hold its data, or fields that hold no data of an
    // instance, is described as it is written.
    [Fact]
    public void DescribesATypeWithFieldsWhoseDataIsWritten()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"amount": {"type": "number"}, "currency": {"type": "string"}}, "required": ["amount", "currency"]}
            """, Schemas.Derive<IncludedFields>());
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"title": {"type": "string"}}, "required": ["title"]}
            """, Schemas.Derive<PropertiesNextToAField>());
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false, "properties": {}}
            """, Schemas.Derive<StaticFieldsOnly>());
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false, "properties": {}}
            """, Schemas.Derive<IgnoredPropertiesOnly>());
    }

    [Fact]
    public void RefusesANumberThatMayBeWrittenAsANamedLiteral()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<HasNamedLiterals>);

        Assert.Contains("since its property 'ratio' may be written as a named floating-point literal such as \"NaN\".", exception.Message);
    }

    [Fact]
    public void RefusesWhatTheSerializerRefusesAndKeepsItsExplanation()
    {
        var collision = Assert.Throws<InvalidOperationException>(Schemas.Derive<HasCollidingNames>);
        Assert.Contains("since 'ArchitectureKit.Tests.SchemaRefusalsTests.HasCollidingNames' cannot be written as JSON.", collision.Message);
        Assert.IsAssignableFrom<InvalidOperationException>(collision.InnerException);

        var ignoreCondition = Assert.Throws<InvalidOperationException>(Schemas.Derive<HasNullConditionOnValue>);
        Assert.Contains("cannot be written as JSON.", ignoreCondition.Message);
        Assert.NotNull(ignoreCondition.InnerException);
    }

    [Fact]
    public void RefusesAnOwnSchemaThatIsNull()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<HasNullSchema>);

        Assert.Contains("its property 'value' uses the type 'ArchitectureKit.Tests.NullSchema', which returns null as its own schema.", exception.Message);
    }

    [Fact]
    public void RefusesAnOwnSchemaThatIsInheritedAndSaysHowToResolveIt()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<FeePaid>);

        Assert.Equal(
            "The schema of 'ArchitectureKit.Tests.FeePaid' cannot be derived, since 'ArchitectureKit.Tests.FeePaid' " +
            "inherits its own schema from 'ArchitectureKit.Tests.Money', and that schema describes " +
            "'ArchitectureKit.Tests.Money' alone. Give 'ArchitectureKit.Tests.FeePaid' its own schema, or use " +
            "composition instead of inheritance.",
            exception.Message);
    }

    [Fact]
    public void RefusesAnInheritedOwnSchemaWhereverItAppears()
    {
        Assert.Contains("'ArchitectureKit.Tests.LateFeePaid' inherits its own schema from 'ArchitectureKit.Tests.Money'",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<LateFeePaid>).Message);
        Assert.Contains("'ArchitectureKit.Tests.Priced<System.String>' inherits its own schema from 'ArchitectureKit.Tests.Money'",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<Priced<string>>).Message);
        Assert.Contains("'ArchitectureKit.Tests.LabeledNote' inherits its own schema from 'ArchitectureKit.Tests.Labeled<System.Int32>'",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<LabeledNote>).Message);
        Assert.Contains("its property 'fee' uses the type 'ArchitectureKit.Tests.FeePaid', which inherits its own schema",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasFee>).Message);
        Assert.Contains("its property 'fee' uses the type 'ArchitectureKit.Tests.FeePaid', which inherits its own schema",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasOptionalFee>).Message);
        Assert.Contains("its property 'fee' uses the type 'ArchitectureKit.Tests.FeePaid', which inherits its own schema",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasNullableFee>).Message);
        Assert.Contains("its property 'fees' uses the type 'ArchitectureKit.Tests.FeePaid', which inherits its own schema",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasFees>).Message);
    }

    // A class that implements the schema again hides the one of its base class, and so is the one
    // whose schema a class deriving from it inherits.
    [Fact]
    public void NamesTheNearestClassThatImplementsTheOwnSchemaThatIsInherited()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<NotedRefund>);

        Assert.Contains(
            "since 'ArchitectureKit.Tests.SchemaRefusalsTests.NotedRefund' inherits its own schema from 'ArchitectureKit.Tests.SchemaRefusalsTests.Refund',",
            exception.Message);
    }

    // An interface that implements the schema for every type that implements it describes none of
    // them, as a base class does not.
    [Fact]
    public void RefusesAnOwnSchemaThatComesFromAnInterface()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<Square>);

        Assert.Contains(
            "since 'ArchitectureKit.Tests.SchemaRefusalsTests.Square' inherits its own schema from 'ArchitectureKit.Tests.SchemaRefusalsTests.IDescribedAsSquare',",
            exception.Message);
    }

    [Fact]
    public void UsesTheOwnSchemaOfATypeThatImplementsItAgain()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"fee": {"type": "object", "additionalProperties": false,
               "properties": {"amount": {"type": "number"}, "reason": {"type": "string", "minLength": 1}},
               "required": ["amount", "reason"]}},
             "required": ["fee"]}
            """, Schemas.Derive<HasFeeWithSchema>());
    }

    [Fact]
    public void DescribesTheInheritedPropertiesOfATypeByTheirTypes()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"reason": {"type": "string"}, "amount": {"type": "number"}},
             "required": ["reason", "amount"]}
            """, Schemas.Derive<FeePaidWithSchema>());
    }

    [Fact]
    public void RefusesACollectionADictionaryAndANullableValueOfATypeThatCannotBeDerived()
    {
        Assert.Contains("its property 'secrets' uses the type 'ArchitectureKit.Tests.Secret'",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasSecrets>).Message);
        Assert.Contains("its property 'optionalSecrets' uses the type 'ArchitectureKit.Tests.Secret'",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasOptionalSecrets>).Message);
        Assert.Contains("its property 'secretsByName' uses the type 'ArchitectureKit.Tests.Secret'",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasSecretsByName>).Message);
        Assert.Contains("its property 'large' uses the type 'System.Int128'",
            Assert.Throws<InvalidOperationException>(Schemas.Derive<HasNullableInt128>).Message);
    }

    [Fact]
    public void NamesThePathOfANestedProperty()
    {
        var exception = Assert.Throws<InvalidOperationException>(Schemas.Derive<HasNestedSecret>);

        Assert.Contains("its property 'inner.secret' uses the type 'ArchitectureKit.Tests.Secret'", exception.Message);
    }

    private sealed class Author
    {
        public List<AuthoredBook> Books { get; init; } = [];
    }

    private sealed class AuthoredBook
    {
        public Author Author { get; init; } = new();
    }

    private sealed class HasSecret
    {
        public Secret Secret { get; init; } = new();
    }

    private sealed class HasSecrets
    {
        public List<Secret> Secrets { get; init; } = [];
    }

    private sealed class HasOptionalSecrets
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<Secret>? OptionalSecrets { get; init; }
    }

    private sealed class HasSecretsByName
    {
        public Dictionary<string, Secret> SecretsByName { get; init; } = [];
    }

    private sealed class HasNestedSecret
    {
        public HasSecret Inner { get; init; } = new();
    }

    private sealed class HasConvertedProperty
    {
        [JsonConverter(typeof(UpperCaseConverter))]
        public string Code { get; init; } = "";
    }

    private sealed class UpperCaseConverter : JsonConverter<string>
    {
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetString() ?? "";

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToUpperInvariant());
    }

    private sealed class HasPrice
    {
        public Price Price { get; init; }
    }

    private readonly struct Price(decimal amount, string currency)
    {
        public readonly decimal Amount = amount;

        public readonly string Currency = currency;
    }

    private sealed class HasPosition
    {
        public Vector3 Position { get; init; }
    }

    private sealed class HasIsbn
    {
        public Isbn Isbn { get; init; }
    }

    private readonly struct Isbn(string value)
    {
        private readonly string _value = value;

        public override string ToString() => _value;
    }

    private sealed class HasDimensions
    {
        public (int Height, int Width) Dimensions { get; init; }
    }

    private sealed class IncludedFields
    {
        [JsonInclude]
        public decimal Amount = 1;

        [JsonInclude]
        public string Currency = "EUR";
    }

    private sealed class PropertiesNextToAField
    {
        public string Title { get; init; } = "";

        public int NotWritten = 2;
    }

    private sealed class StaticFieldsOnly
    {
        public const string Name = "static";

        public static int Version { get; set; } = 1;

        public static readonly int Revision = 1;
    }

    private sealed class IgnoredPropertiesOnly
    {
        [JsonIgnore]
        public string Cache { get; init; } = "";
    }

    private sealed class HasDateTime
    {
        public DateTime At { get; init; }
    }

    private sealed class HasNullableDateTime
    {
        public DateTime? Until { get; init; }
    }

    private sealed class HasDateTimes
    {
        public List<DateTime> Dates { get; init; } = [];
    }

    private sealed class HasDateTimeKeys
    {
        public Dictionary<DateTime, int> ByDate { get; init; } = [];
    }

    private sealed class HasAddressKeys
    {
        public Dictionary<Address, int> ByAddress { get; init; } = [];
    }

    [JsonDerivedType(typeof(Circle), "circle")]
    private class Shape
    {
    }

    private sealed class Circle : Shape
    {
    }

    private sealed class HasShape
    {
        public Shape Shape { get; init; } = new();
    }

    private sealed class WithExtensionData
    {
        public string Title { get; init; } = "";

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Rest { get; init; }
    }

    private interface IShape
    {
        int Sides { get; }
    }

    private abstract class AbstractShape
    {
        public int Sides { get; init; }
    }

    private sealed class HasInterface
    {
        public IShape? Shape { get; init; }
    }

    private sealed class HasAbstractClass
    {
        public AbstractShape? Shape { get; init; }
    }

    private sealed class HasInt128
    {
        public Int128 Large { get; init; }
    }

    private sealed class HasNullableInt128
    {
        public Int128? Large { get; init; }
    }

    private sealed class HasDelegate
    {
        public Action Callback { get; init; } = () => { };
    }

    private sealed class HasNamedLiterals
    {
        [JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)]
        public double Ratio { get; init; }
    }

    private sealed class HasCollidingNames
    {
        public int Name { get; init; }

        [JsonPropertyName("name")]
        public int Other { get; init; }
    }

    private sealed class HasNullConditionOnValue
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int Number { get; init; }
    }

    private sealed class HasNullSchema
    {
        public NullSchema Value { get; init; } = new();
    }

    private sealed class HasFee
    {
        public FeePaid Fee { get; init; } = new();
    }

    private sealed class HasOptionalFee
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public FeePaid? Fee { get; init; }
    }

    private sealed class HasNullableFee
    {
        public FeePaid? Fee { get; init; }
    }

    private sealed class HasFees
    {
        public List<FeePaid> Fees { get; init; } = [];
    }

    // Refund implements the schema again, hiding the one of Money.
    private class Refund : Money, IDescribesSchema
    {
        public string Reason { get; init; } = "";

        static JsonObject IDescribesSchema.Schema => new()
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = new JsonObject
            {
                ["amount"] = new JsonObject { ["type"] = "number" },
                ["reason"] = new JsonObject { ["type"] = "string" },
            },
            ["required"] = new JsonArray("amount", "reason"),
        };
    }

    private sealed class NotedRefund : Refund
    {
        public string Note { get; init; } = "";
    }

    private interface IDescribedAsSquare : IDescribesSchema
    {
        static JsonObject IDescribesSchema.Schema => new() { ["type"] = "object", ["required"] = new JsonArray("side") };
    }

    private sealed class Square : IDescribedAsSquare
    {
        public double Side { get; init; }
    }

    private sealed class HasFeeWithSchema
    {
        public FeePaidWithSchema Fee { get; init; } = new();
    }
}

// An own schema can be null only if the nullable annotations are ignored, which is what code
// without a nullable context does, so this type is declared without one on purpose.
#nullable disable
internal sealed class NullSchema : IDescribesSchema
{
    public static JsonObject Schema => null;
}
#nullable restore
