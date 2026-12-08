using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Xunit;

namespace ArchitectureKit.Tests;

// Whether two values are the same, as the state cache compares the initial values of two states
// of the same type. Every pair is checked both ways.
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
        { "a list and an array of the same elements", new List<int> { 1 }, new[] { 1 } },
        { "a reference that appears twice and two references to different values", Twice(new Box(1)), new[] { new Box(1), new Box(2) } },
    };

    // An array that holds the same reference twice, which is compared against two references, one
    // after the other, so that a pair of references compared before must not stand for the second.
    private static Box[] Twice(Box box) => [box, box];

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
