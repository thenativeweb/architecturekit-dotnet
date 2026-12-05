using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Numerics;
using Xunit;

namespace ArchitectureKit.Tests;

public class ImmutabilityTests
{
    public static TheoryData<Type> ImmutableTypes =>
    [
        typeof(bool),
        typeof(char),
        typeof(int),
        typeof(ulong),
        typeof(double),
        typeof(decimal),
        typeof(string),
        typeof(DayOfWeek),
        typeof(DateTime),
        typeof(DateTimeOffset),
        typeof(TimeSpan),
        typeof(DateOnly),
        typeof(TimeOnly),
        typeof(Guid),
        typeof(Int128),
        typeof(BigInteger),
        typeof(Uri),
        typeof(int?),
        typeof((int Count, string Title)),
        typeof(KeyValuePair<string, int>),
        typeof(Tuple<int, string>),
        typeof(PositionalBook),
        typeof(InitBook),
        typeof(ReadonlyFieldBook),
        typeof(MutableFieldsStruct),
        typeof(DerivedFromImmutable),
        typeof(Node),
        typeof(ImmutableArray<string>),
        typeof(ImmutableList<PositionalBook>),
        typeof(ImmutableDictionary<string, int>),
        typeof(ImmutableHashSet<Guid>),
        typeof(ImmutableSortedDictionary<string, int>),
        typeof(ImmutableSortedSet<int>),
        typeof(ImmutableQueue<int>),
        typeof(ImmutableStack<int>),
        typeof(FrozenDictionary<string, int>),
        typeof(FrozenSet<string>),
    ];

    public static TheoryData<Type> MutableTypes =>
    [
        typeof(object),
        typeof(int[]),
        typeof(string[]),
        typeof(List<string>),
        typeof(Dictionary<string, int>),
        typeof(IReadOnlyList<string>),
        typeof(IImmutableList<string>),
        typeof(Func<int>),
        typeof(SettableBook),
        typeof(PrimaryConstructorBook),
        typeof(MutableFieldBook),
        typeof(BookWithLoans),
        typeof(StructWithList),
        typeof(AbstractBook),
        typeof(DerivedFromMutable),
        typeof(ImmutableList<List<string>>),
        typeof(ImmutableDictionary<string, string[]>),
        typeof((int Count, List<string> Titles)),
    ];

    [Theory]
    [MemberData(nameof(ImmutableTypes))]
    public void TakesATypeForImmutableIfItsValuesCannotBeChanged(Type type)
    {
        Assert.True(Immutability.IsImmutable(type));
    }

    [Theory]
    [MemberData(nameof(MutableTypes))]
    public void TakesATypeForMutableIfItsValuesCanBeChanged(Type type)
    {
        Assert.False(Immutability.IsImmutable(type));
    }

    [Fact]
    public void SharesNothingThatIsNull()
    {
        Assert.False(Immutability.SharesData(null));
        Assert.False(Immutability.SharesData(new BookWithLoans("2001", null)));
        Assert.False(Immutability.SharesData(new StructWithList()));
    }

    [Fact]
    public void SharesNothingThatIsImmutable()
    {
        Assert.False(Immutability.SharesData(42));
        Assert.False(Immutability.SharesData("2001"));
        Assert.False(Immutability.SharesData(new PositionalBook("2001", 3)));
        Assert.False(Immutability.SharesData(ImmutableList.Create("2001")));
    }

    // An empty array has no element that could be changed.
    [Fact]
    public void SharesNothingWithAnEmptyArray()
    {
        Assert.False(Immutability.SharesData(Array.Empty<string>()));
        Assert.False(Immutability.SharesData(new ArrayBook([])));
        Assert.True(Immutability.SharesData(new ArrayBook(["2001"])));
    }

    [Fact]
    public void SharesWhatCanBeChanged()
    {
        Assert.True(Immutability.SharesData(new List<string>()));
        Assert.True(Immutability.SharesData(new BookWithLoans("2001", [])));
        Assert.True(Immutability.SharesData(new StructWithList { Titles = [] }));
        Assert.True(Immutability.SharesData(new SettableBook { Title = "2001" }));
        Assert.True(Immutability.SharesData(new Holder(new List<string>())));
    }

    // A function holds nothing of the state, but code, so a copy of it shares nothing that could
    // be changed through the state.
    [Fact]
    public void SharesNothingWithAFunction()
    {
        Assert.False(Immutability.SharesData(new Holder((Func<int>)(() => 42))));
    }

    [Fact]
    public void FollowsAReferenceToItself()
    {
        Assert.False(Immutability.SharesData(new Holder(self: true)));
    }

    public sealed record PositionalBook(string Title, int Copies);

    public sealed record InitBook
    {
        public string Title { get; init; } = "";
    }

    public sealed class ReadonlyFieldBook(string title)
    {
        public readonly string Title = title;
    }

    public struct MutableFieldsStruct
    {
        public int Count;

        public string Title;
    }

    public record ImmutableBase(string Title);

    public sealed record DerivedFromImmutable(string Title, int Copies) : ImmutableBase(Title);

    public sealed record Node(int Value, Node? Next);

    public sealed class SettableBook
    {
        public string Title { get; set; } = "";
    }

    public sealed class PrimaryConstructorBook(string title)
    {
        public string Title => title;
    }

    public sealed class MutableFieldBook
    {
        public string Title = "";
    }

    public sealed record BookWithLoans(string Title, List<string>? Loans);

    public sealed record ArrayBook(string[] Titles);

    public struct StructWithList
    {
        public List<string>? Titles;
    }

    public abstract record AbstractBook(string Title);

    public record MutableBase
    {
        public string Title { get; set; } = "";
    }

    public sealed record DerivedFromMutable(int Copies) : MutableBase;

    public sealed class Holder
    {
        private readonly object? _value;

        public Holder(object value)
        {
            _value = value;
        }

        public Holder(bool self)
        {
            _value = self ? this : null;
        }

        public object? Value => _value;
    }
}
