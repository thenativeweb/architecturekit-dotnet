using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace ArchitectureKit.Tests;

// Whether two values are the same, as the state cache compares the initial values of two states
// of the same type, and whether they hold the same content, as ExpectItemsAsync compares items.
// Every pair is checked both ways.
public class SamenessTests
{
    public static TheoryData<string, object?, object?> SameValues => new()
    {
        { "two nulls", null, null },
        { "two equal numbers", 1, 1 },
        { "two equal strings that are different instances", "text", new string(['t', 'e', 'x', 't']) },
        { "two NaNs", double.NaN, double.NaN },
        { "two NaNs of float", float.NaN, float.NaN },
        { "0 and -0", 0.0, -0.0 },
        { "two equal values of an enum", DayOfWeek.Friday, DayOfWeek.Friday },
        { "two decimals that differ only in their scale, which Equals takes for equal", 1.0m, 1.00m },
        { "two times of the same instant with different offsets, which Equals takes for equal", new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 5, 13, 0, 0, TimeSpan.FromHours(1)) },
        { "two equal addresses", new Uri("https://www.eventsourcingdb.io"), new Uri("https://www.eventsourcingdb.io") },
        { "two delegates, which cannot be compared", (Func<int, int>)(number => number + 1), (Func<int, int>)(number => number * 2) },
        { "two records with lists of the same elements", new Shelf("fiction", ["2001"]), new Shelf("fiction", ["2001"]) },
        { "two classes with the same private fields", new Secret("a"), new Secret("a") },
        { "two classes with the same fields of their base class", new Derived("a", 1), new Derived("a", 1) },
        { "two structs with the same fields", new Point(1, 2), new Point(1, 2) },
        { "two arrays of the same elements", new[] { 1, 2 }, new[] { 1, 2 } },
        { "two two-dimensional arrays of the same elements", new[,] { { 1, 2 } }, new[,] { { 1, 2 } } },
        { "two lists of the same elements with different capacities", new List<int>(10) { 1 }, new List<int> { 1 } },
        { "two dictionaries of the same entries added in another order", new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }, new Dictionary<string, int> { ["b"] = 2, ["a"] = 1 } },
        { "two dictionaries with a NaN key, which .NET finds again", new Dictionary<double, int> { [double.NaN] = 1 }, new Dictionary<double, int> { [double.NaN] = 1 } },
        { "two sets of the same elements", new HashSet<int> { 1, 2 }, new HashSet<int> { 1, 2 } },
        { "two immutable arrays of the same elements", ImmutableArray.Create(1, 2), ImmutableArray.Create(1, 2) },
        { "two immutable arrays that are not set", default(ImmutableArray<int>), default(ImmutableArray<int>) },
        { "two JSON elements that are not set", default(JsonElement), default(JsonElement) },
        { "two immutable lists of the same elements", ImmutableList.Create("a", "b"), ImmutableList.Create("a", "b") },
        { "two tuples of lists of the same elements", (1, new List<int> { 1 }), (1, new List<int> { 1 }) },
        { "two objects holding equal numbers", new Box(1), new Box(1) },
    };

    public static TheoryData<string, object?, object?> DifferentValues => new()
    {
        { "null and a number", null, 0 },
        { "null and an empty string", null, "" },
        { "two different numbers", 1, 2 },
        { "two numbers of different types", 1, 1L },
        { "two different strings", "a", "b" },
        { "a NaN and 0", double.NaN, 0.0 },
        { "two different values of an enum", DayOfWeek.Friday, DayOfWeek.Monday },
        { "a delegate and null", (Func<int, int>)(number => number), null },
        { "two records with lists of different elements", new Shelf("fiction", ["2001"]), new Shelf("fiction", ["2010"]) },
        { "two records with lists of different lengths", new Shelf("fiction", ["2001"]), new Shelf("fiction", ["2001", "2010"]) },
        { "two classes with different private fields", new Secret("a"), new Secret("b") },
        { "two classes with different fields of their base class", new Derived("a", 1), new Derived("b", 1) },
        { "two structs with different fields", new Point(1, 2), new Point(2, 1) },
        { "two arrays of different lengths", new[] { 1 }, new[] { 1, 2 } },
        { "two two-dimensional arrays of different dimensions", new int[2, 1], new int[1, 2] },
        { "two lists of different elements", new List<int> { 1 }, new List<int> { 2 } },
        { "two dictionaries with different values", new Dictionary<string, int> { ["a"] = 1 }, new Dictionary<string, int> { ["a"] = 2 } },
        { "two dictionaries with different keys", new Dictionary<string, int> { ["a"] = 1 }, new Dictionary<string, int> { ["b"] = 1 } },
        { "two dictionaries of different lengths", new Dictionary<string, int> { ["a"] = 1 }, new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 } },
        { "two sets of different elements", new HashSet<int> { 1 }, new HashSet<int> { 2 } },
        { "two immutable arrays of different elements", ImmutableArray.Create(1), ImmutableArray.Create(2) },
        { "an immutable array that is not set and an empty one", default(ImmutableArray<int>), ImmutableArray<int>.Empty },
        { "two objects holding numbers of different types", new Box(1), new Box(1L) },
        { "a reference that appears twice and two references to different values", Twice(new Box(1)), new[] { new Box(1), new Box(2) } },
        { "a list and an array of different elements", new List<int> { 1 }, new[] { 2 } },
        { "a list and an array of different lengths", new List<int> { 1 }, new[] { 1, 2 } },
        { "a dictionary and an immutable dictionary with different values", new Dictionary<string, int> { ["a"] = 1 }, ImmutableDictionary.CreateRange([KeyValuePair.Create("a", 2)]) },
        { "a dictionary and a list of its entries", new Dictionary<string, int> { ["a"] = 1 }, new List<KeyValuePair<string, int>> { KeyValuePair.Create("a", 1) } },
        { "a string and an array of its characters", "ab", new[] { 'a', 'b' } },
        { "a two-dimensional array and a one-dimensional one of the same elements", new[,] { { 1, 2 } }, new[] { 1, 2 } },
        { "a collection of an application and a list of the same elements", new Tags("imported") { "a" }, new List<string> { "a" } },
        { "a lazy sequence and a list of the same elements", Enumerable.Range(1, 2).Select(number => number), new List<int> { 1, 2 } },
        { "an immutable array that is not set and an empty list", default(ImmutableArray<int>), new List<int>() },
        { "two JSON objects of different content", JsonNode.Parse("""{"a":1}"""), JsonNode.Parse("""{"a":2}""") },
        { "two JSON elements of different content", JsonSerializer.SerializeToElement(new { a = 1 }), JsonSerializer.SerializeToElement(new { a = 2 }) },
        { "a JSON element that is not set and one that is", default(JsonElement), JsonSerializer.SerializeToElement(new { a = 1 }) },
    };

    // Values that the state cache tells apart, since they are of different types, or compared by
    // reference, but that hold the same content, so items that hold them are the same.
    public static TheoryData<string, object?, object?> SameContentsOnly => new()
    {
        { "a list and an array of the same elements", new List<int> { 1 }, new[] { 1 } },
        { "a list and the list that a collection expression creates", new List<string> { "a" }, Single("a") },
        { "the lists that two collection expressions create", Single("a"), Spread("a") },
        { "an immutable list and a list of the same elements", ImmutableList.Create("a"), new List<string> { "a" } },
        { "an immutable array and a list of the same elements", ImmutableArray.Create(1), new List<int> { 1 } },
        { "a read-only collection and a list of the same elements", new List<int> { 1 }.AsReadOnly(), new List<int> { 1 } },
        { "a dictionary and an immutable dictionary of the same entries", new Dictionary<string, int> { ["a"] = 1 }, ImmutableDictionary.CreateRange([KeyValuePair.Create("a", 1)]) },
        { "a dictionary and a frozen dictionary of the same entries", new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }, new Dictionary<string, int> { ["b"] = 2, ["a"] = 1 }.ToFrozenDictionary() },
        { "two records whose lists were created differently", new Tagged("a", new List<string> { "x", "y" }), new Tagged("a", Spread("x", "y")) },
        { "two JSON objects of the same content", JsonNode.Parse("""{"a":1,"b":[true]}"""), new JsonObject { ["a"] = 1, ["b"] = new JsonArray(true) } },
        { "two JSON objects whose properties are in another order", JsonNode.Parse("""{"a":1,"b":2}"""), JsonNode.Parse("""{"b":2,"a":1}""") },
        { "two JSON values that were made differently", JsonValue.Create(1), JsonNode.Parse("1") },
        { "two JSON elements of the same content", JsonSerializer.SerializeToElement(new { a = 1 }), JsonSerializer.Deserialize<JsonElement>("""{"a":1}""") },
    };

    // An array that holds the same reference twice, which is compared against two references, one
    // after the other, so that a pair of references compared before must not stand for the second.
    private static Box[] Twice(Box box) => [box, box];

    // The compiler creates a type of its own for each kind of collection expression of an interface
    // type, so a list of one element and a list spread from an array are of two different types.
    private static IReadOnlyList<string> Single(string value) => [value];

    private static IReadOnlyList<string> Spread(params string[] values) => [.. values];

    [Theory]
    [MemberData(nameof(SameValues))]
    public void TakesTheseForTheSame(string name, object? left, object? right)
    {
        _ = name;

        Assert.True(Sameness.IsSame(left, right));
        Assert.True(Sameness.IsSame(right, left));
    }

    [Theory]
    [MemberData(nameof(DifferentValues))]
    public void TellsTheseApart(string name, object? left, object? right)
    {
        _ = name;

        Assert.False(Sameness.IsSame(left, right));
        Assert.False(Sameness.IsSame(right, left));
    }

    [Theory]
    [MemberData(nameof(SameValues))]
    [MemberData(nameof(SameContentsOnly))]
    public void TakesTheContentOfTheseForTheSame(string name, object? left, object? right)
    {
        _ = name;

        Assert.True(Sameness.IsSameContent(left, right));
        Assert.True(Sameness.IsSameContent(right, left));
    }

    [Theory]
    [MemberData(nameof(DifferentValues))]
    public void TellsTheContentOfTheseApart(string name, object? left, object? right)
    {
        _ = name;

        Assert.False(Sameness.IsSameContent(left, right));
        Assert.False(Sameness.IsSameContent(right, left));
    }

    [Theory]
    [MemberData(nameof(SameContentsOnly))]
    public void TellsTheseApartForTheStateCache(string name, object? left, object? right)
    {
        _ = name;

        Assert.False(Sameness.IsSame(left, right));
        Assert.False(Sameness.IsSame(right, left));
    }

    [Fact]
    public void EndsACycleOfCollectionsOfDifferentTypes()
    {
        var left = new object[1];
        left[0] = left;
        var right = new List<object>();
        right.Add(right);

        Assert.True(Sameness.IsSameContent(left, right));
    }

    [Fact]
    public void TakesEveryValueForTheSameAsItself()
    {
        var node = new Node(double.NaN);

        Assert.True(Sameness.IsSame(node, node));
    }

    [Fact]
    public void EndsACycleOfReferences()
    {
        var left = new Node(1);
        left.Next = left;
        var right = new Node(1);
        right.Next = right;

        Assert.True(Sameness.IsSame(left, right));

        right.Next = new Node(2);
        Assert.False(Sameness.IsSame(left, right));
    }

    [Fact]
    public void EndsACycleOfDictionaries()
    {
        var left = new Dictionary<string, object>();
        left["self"] = left;
        var right = new Dictionary<string, object>();
        right["self"] = right;

        Assert.True(Sameness.IsSame(left, right));
    }

    [Fact]
    public void EndsACycleOfArrays()
    {
        var left = new object[1];
        left[0] = left;
        var right = new object[1];
        right[0] = right;

        Assert.True(Sameness.IsSame(left, right));
    }

    public sealed record Shelf(string Genre, List<string> Titles);

    public sealed record Tagged(string Id, IReadOnlyList<string> Tags);

    // A collection of an application, which may hold more than its elements.
    public sealed class Tags(string source) : List<string>
    {
        public string Source { get; } = source;
    }

    public sealed class Secret(string value)
    {
        private readonly string _value = value;

        public override string ToString() => _value;
    }

    public class Base(string name)
    {
        public string Name { get; } = name;
    }

    public sealed class Derived(string name, int number) : Base(name)
    {
        public int Number { get; } = number;
    }

    public readonly record struct Point(int X, int Y);

    public sealed record Box(object Value);

    public sealed class Node(double value)
    {
        public double Value { get; } = value;

        public Node? Next { get; set; }
    }
}
