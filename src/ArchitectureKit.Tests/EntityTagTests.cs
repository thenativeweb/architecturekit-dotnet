using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace ArchitectureKit.Tests;

public class EntityTagTests
{
    // The test vectors of FNV-1a with 64 bits, as its authors publish them.
    [Theory]
    [InlineData("", 0xcbf29ce484222325UL)]
    [InlineData("a", 0xaf63dc4c8601ec8cUL)]
    [InlineData("foobar", 0x85944171f73967e8UL)]
    public void HashesWithFnv1aOf64Bits(string text, ulong hash)
    {
        Assert.Equal(hash, Fnv1a64.Of(text));
    }

    [Fact]
    public void TagsTheRevisionWithTheResourceAndTheQuery()
    {
        var tag = EntityTags.Of(Request("/books", "?page=2"), "42", new FindBooks("Dune", 2), varies: null);

        Assert.NotNull(tag);
        Assert.Matches(new Regex("^\"42-[0-9a-f]{1,16}\"$"), tag);
    }

    // A view that has seen nothing has no revision that a caller could hold.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void TagsNothingWithoutARevision(string? revision)
    {
        Assert.Null(EntityTags.Of(Request("/books"), revision, new FindBooks("Dune", 2), varies: null));
    }

    [Fact]
    public void TagsEqualQueriesAlike()
    {
        Assert.Equal(TagOf(new FindBooks("Dune", 2)), TagOf(new FindBooks("Dune", 2)));
        Assert.Equal(TagOf(null), TagOf(null));
    }

    // Every query over the same view shares its revision, so a tag that held nothing else would
    // match across resources and across callers.
    [Fact]
    public void TagsTheResourceAndTheQueryApart()
    {
        var tag = EntityTags.Of(Request("/books", "?page=2"), "42", new FindBooks("Dune", 2), varies: null);

        Assert.NotEqual(tag, EntityTags.Of(Request("/books", "?page=2"), "43", new FindBooks("Dune", 2), varies: null));
        Assert.NotEqual(tag, EntityTags.Of(Request("/loans", "?page=2"), "42", new FindBooks("Dune", 2), varies: null));
        Assert.NotEqual(tag, EntityTags.Of(Request("/books", "?page=3"), "42", new FindBooks("Dune", 2), varies: null));
        Assert.NotEqual(tag, EntityTags.Of(Request("/books", "?page=2"), "42", new FindBooks("Dune", 3), varies: null));
        Assert.NotEqual(tag, EntityTags.Of(Request("/books", "?page=2"), "42", new FindBooks("Emma", 2), varies: null));
        Assert.NotEqual(tag, EntityTags.Of(Request("/books", "?page=2"), "42", new FindLoans("Dune", 2), varies: null));
        Assert.NotEqual(tag, EntityTags.Of(Request("/books", "?page=2"), "42", null, varies: null));
    }

    [Fact]
    public void TagsWhatTheAnswerVariesWith()
    {
        var english = EntityTags.Of(Request("/books"), "42", new FindBooks("Dune", 2), _ => "en");

        Assert.Equal(english, EntityTags.Of(Request("/books"), "42", new FindBooks("Dune", 2), _ => "en"));
        Assert.NotEqual(english, EntityTags.Of(Request("/books"), "42", new FindBooks("Dune", 2), _ => "de"));
        Assert.NotEqual(english, EntityTags.Of(Request("/books"), "42", new FindBooks("Dune", 2), varies: null));
    }

    [Fact]
    public void HandsWhatTheAnswerVariesWithTheRequest()
    {
        var httpContext = Request("/books");
        HttpContext? received = null;

        EntityTags.Of(httpContext, "42", new FindBooks("Dune", 2), request =>
        {
            received = request;

            return "en";
        });

        Assert.Same(httpContext, received);
    }

    [Fact]
    public void SpellsOutEveryField()
    {
        Assert.NotEqual(TagOf(new WithPrivateField("Dune", 1)), TagOf(new WithPrivateField("Dune", 2)));
        Assert.NotEqual(TagOf(new WithBaseField("Dune", 1)), TagOf(new WithBaseField("Dune", 2)));
    }

    [Fact]
    public void SpellsOutTheTypeThatAFieldHolds()
    {
        Assert.NotEqual(TagOf(new WithObject(1)), TagOf(new WithObject(1L)));
        Assert.NotEqual(TagOf(new WithObject("1")), TagOf(new WithObject(1)));
        Assert.NotEqual(TagOf(new WithObject(null)), TagOf(new WithObject("null")));
    }

    [Fact]
    public void SpellsOutStringsUnambiguously()
    {
        Assert.NotEqual(TagOf(new WithTwoStrings("a\",\"b", "c")), TagOf(new WithTwoStrings("a", "b\",\"c")));
        Assert.NotEqual(TagOf(new WithTwoStrings("a\\", "b")), TagOf(new WithTwoStrings("a", "\\b")));
    }

    [Fact]
    public void SpellsOutListsInTheirOrder()
    {
        Assert.Equal(TagOf(new WithList(["a", "b"])), TagOf(new WithList(["a", "b"])));
        Assert.NotEqual(TagOf(new WithList(["a", "b"])), TagOf(new WithList(["b", "a"])));
        Assert.NotEqual(TagOf(new WithList(["a,b"])), TagOf(new WithList(["a", "b"])));
        Assert.NotEqual(TagOf(new WithList([])), TagOf(new WithList(null)));
    }

    // A list that grew holds more room than one that was built at once, which does not change
    // what it holds.
    [Fact]
    public void SpellsOutListsByWhatTheyHold()
    {
        var grown = new List<string>();
        grown.Add("a");
        grown.Add("b");
        grown.Add("c");
        grown.RemoveAt(2);

        Assert.Equal(TagOf(new WithList(grown)), TagOf(new WithList(new List<string> { "a", "b" })));
        Assert.Equal(TagOf(new WithArray(["a", "b"])), TagOf(new WithArray(["a", "b"])));
        Assert.NotEqual(TagOf(new WithArray(["a", "b"])), TagOf(new WithArray(["b", "a"])));
    }

    // The order in which a dictionary or a set hands out its entries says nothing about what it
    // holds.
    [Fact]
    public void SpellsOutDictionariesAndSetsWhateverTheirOrder()
    {
        var forward = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 };
        var backward = new Dictionary<string, int> { ["b"] = 2, ["a"] = 1 };

        Assert.Equal(TagOf(new WithDictionary(forward)), TagOf(new WithDictionary(backward)));
        Assert.NotEqual(TagOf(new WithDictionary(forward)), TagOf(new WithDictionary(new Dictionary<string, int> { ["a"] = 1, ["b"] = 3 })));
        Assert.Equal(TagOf(new WithSet(new HashSet<string> { "a", "b" })), TagOf(new WithSet(new HashSet<string> { "b", "a" })));
        Assert.NotEqual(TagOf(new WithSet(new HashSet<string> { "a", "b" })), TagOf(new WithSet(new HashSet<string> { "a", "c" })));
        Assert.Equal(TagOf(new WithImmutableDictionary(ImmutableDictionary.CreateRange(forward))), TagOf(new WithImmutableDictionary(ImmutableDictionary.CreateRange(backward))));

        var keys = Enumerable.Range(0, 50).Select(index => $"key-{index}").ToList();
        var manyForward = keys.ToDictionary(key => key, key => key.Length);
        var manyBackward = Enumerable.Reverse(keys).ToDictionary(key => key, key => key.Length);
        Assert.Equal(TagOf(new WithDictionary(manyForward)), TagOf(new WithDictionary(manyBackward)));
    }

    // What JSON leaves out of a query still tells queries apart, since the tag is taken over the
    // query, rather than over its JSON.
    [Fact]
    public void SpellsOutMembersThatJsonLeavesOut()
    {
        Assert.NotEqual(TagOf(new WithIgnoredMember("Dune", 1)), TagOf(new WithIgnoredMember("Dune", 2)));
    }

    // A member that refers to an object is spelled out by what the object holds, rather than by
    // which instance it is.
    [Fact]
    public void SpellsOutWhatAMemberRefersTo()
    {
        Assert.NotEqual(TagOf(new WithTwoNodes(new Node("a"), new Node("b"))), TagOf(new WithTwoNodes(new Node("a"), new Node("c"))));
    }

    [Fact]
    public void SpellsOutNumbersAndDatesExactly()
    {
        Assert.NotEqual(TagOf(new WithNumbers(0.1, 1m, DateTimeOffset.UnixEpoch)), TagOf(new WithNumbers(0.1000000000000001, 1m, DateTimeOffset.UnixEpoch)));
        Assert.NotEqual(TagOf(new WithNumbers(0.1, 1m, DateTimeOffset.UnixEpoch)), TagOf(new WithNumbers(0.1, 2m, DateTimeOffset.UnixEpoch)));
        Assert.NotEqual(TagOf(new WithNumbers(0.1, 1m, DateTimeOffset.UnixEpoch)), TagOf(new WithNumbers(0.1, 1m, DateTimeOffset.UnixEpoch.AddTicks(1))));
        Assert.NotEqual(TagOf(new WithNumbers(0.1, 1m, DateTimeOffset.UnixEpoch)), TagOf(new WithNumbers(0.1, 1m, DateTimeOffset.UnixEpoch.ToOffset(TimeSpan.FromHours(1)))));
    }

    // A function, a pointer, or a value that holds itself has nothing that could be written down,
    // so the answer goes without a tag rather than with one that might match where it should not.
    [Fact]
    public void TagsNothingForAQueryThatCannotBeSpelledOut()
    {
        var function = new Func<int>(() => 1);
        var holdsItself = new Node("a");
        holdsItself.Next = holdsItself;
        var dictionaryThatHoldsItself = new Dictionary<string, object>();
        dictionaryThatHoldsItself["self"] = dictionaryThatHoldsItself;
        var listThatHoldsItself = new List<object>();
        listThatHoldsItself.Add(listThatHoldsItself);

        Assert.Null(TagOf(new WithObject(function)));
        Assert.Null(TagOf(new WithObject(new WithObject(function))));
        Assert.Null(TagOf(new WithObject(new Dictionary<string, object> { ["count"] = function })));
        Assert.Null(TagOf(new WithObject(new Dictionary<object, int> { [function] = 1 })));
        Assert.Null(TagOf(new WithObject(new List<object> { "a", function })));
        Assert.Null(TagOf(new WithObject(IntPtr.Zero)));
        Assert.Null(TagOf(holdsItself));
        Assert.Null(TagOf(new WithObject(dictionaryThatHoldsItself)));
        Assert.Null(TagOf(new WithObject(listThatHoldsItself)));
    }

    // The same value twice is no value that holds itself.
    [Fact]
    public void SpellsOutTheSameValueTwice()
    {
        var shared = new Node("a");

        Assert.NotNull(TagOf(new WithTwoNodes(shared, shared)));
        Assert.Equal(TagOf(new WithTwoNodes(shared, shared)), TagOf(new WithTwoNodes(new Node("a"), new Node("a"))));
    }

    // A chain too long to follow goes without a tag, rather than ending the process.
    [Fact]
    public void TagsNothingForAQueryTooDeepToSpellOut()
    {
        var first = new Node("0");
        var last = first;
        for (var index = 1; index < 1_000_000; index++)
        {
            last.Next = new Node(index.ToString(System.Globalization.CultureInfo.InvariantCulture));
            last = last.Next;
        }

        Assert.Null(TagOf(first));
    }

    [Theory]
    [InlineData("\"42-a\"", true)]
    [InlineData("W/\"42-a\"", true)]
    [InlineData("*", true)]
    [InlineData("\"41-a\", \"42-a\"", true)]
    [InlineData(" ,\t\"42-a\"", true)]
    [InlineData("\"a,b\", \"42-a\"", true)]
    [InlineData("\"42-b\"", false)]
    [InlineData("42-a", false)]
    [InlineData("\"42-a", false)]
    [InlineData("junk, \"42-a\"", false)]
    [InlineData("", false)]
    public void ComparesTagsAsIfNoneMatchHasIt(string ifNoneMatch, bool isHeld)
    {
        var httpContext = Request("/books");
        httpContext.Request.Headers.IfNoneMatch = ifNoneMatch;

        Assert.Equal(isHeld, EntityTags.AreHeldBy(httpContext, "\"42-a\""));
    }

    // A header that HTTP sends over several lines is one list.
    [Fact]
    public void ComparesTagsOverSeveralLines()
    {
        var httpContext = Request("/books");
        httpContext.Request.Headers.IfNoneMatch = new(["\"41-a\"", "\"42-a\""]);

        Assert.True(EntityTags.AreHeldBy(httpContext, "\"42-a\""));
    }

    [Fact]
    public void ComparesNoTagWithoutIfNoneMatch()
    {
        Assert.False(EntityTags.AreHeldBy(Request("/books"), "\"42-a\""));
    }

    private static string? TagOf(object? query) => EntityTags.Of(Request("/books"), "42", query, varies: null);

    private static DefaultHttpContext Request(string path, string queryString = "")
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = "QUERY";
        httpContext.Request.Path = path;
        httpContext.Request.QueryString = new QueryString(queryString.Length == 0 ? null : queryString);

        return httpContext;
    }

    private sealed record FindBooks(string Title, int Page);

    private sealed record FindLoans(string Title, int Page);

    private sealed class WithPrivateField(string title, int page)
    {
        public string Title { get; } = title;

        private readonly int _page = page;

        public override string ToString() => $"{Title} {_page}";
    }

    private class Base(int page)
    {
        private readonly int _page = page;

        public override string ToString() => _page.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class WithBaseField(string title, int page) : Base(page)
    {
        public string Title { get; } = title;
    }

    private sealed record WithObject(object? Value);

    private sealed record WithTwoStrings(string First, string Second);

    private sealed record WithIgnoredMember(string Title, [property: JsonIgnore] int Page);

    private sealed record WithList(List<string>? Items);

    private sealed record WithArray(string[] Items);

    private sealed record WithDictionary(Dictionary<string, int> Entries);

    private sealed record WithImmutableDictionary(ImmutableDictionary<string, int> Entries);

    private sealed record WithSet(HashSet<string> Items);

    private sealed record WithNumbers(double Rating, decimal Price, DateTimeOffset Since);

    private sealed record WithTwoNodes(Node First, Node Second);

    private sealed class Node(string name)
    {
        public string Name { get; } = name;

        public Node? Next { get; set; }
    }
}
