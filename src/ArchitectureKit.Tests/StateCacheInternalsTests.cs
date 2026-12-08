using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Xunit;

namespace ArchitectureKit.Tests;

public class StateCacheInternalsTests
{
    private static readonly StateShape _shape = Shape(new State<Book>(new Book(false)));

    [Fact]
    public void ReturnsWhatWasPut()
    {
        var cache = new StateCache(10);

        cache.Put("/books/42", _shape, new Book(true), "7");

        Assert.True(cache.TryGet<Book>("/books/42", out var cached));
        Assert.Equal(new Book(true), cached.State);
        Assert.Equal("7", cached.LastEventId);
        Assert.Same(_shape, cached.Shape);
    }

    [Fact]
    public void HoldsNothingForASubjectItWasNotGiven()
    {
        var cache = new StateCache(10);
        cache.Put("/books/42", _shape, new Book(true), "7");

        Assert.False(cache.TryGet<Book>("/books/43", out _));
    }

    [Fact]
    public void EvictsTheSubjectUsedLeastRecently()
    {
        var cache = new StateCache(2);
        cache.Put("/books/1", _shape, new Book(false), "1");
        cache.Put("/books/2", _shape, new Book(false), "2");

        Assert.True(cache.TryGet<Book>("/books/1", out _));
        cache.Put("/books/3", _shape, new Book(false), "3");

        Assert.True(cache.TryGet<Book>("/books/1", out _));
        Assert.False(cache.TryGet<Book>("/books/2", out _));
        Assert.True(cache.TryGet<Book>("/books/3", out _));
    }

    [Fact]
    public void CountsASubjectThatIsGivenAgainOnce()
    {
        var cache = new StateCache(1);

        cache.Put("/books/1", _shape, new Book(false), "1");
        cache.Put("/books/1", _shape, new Book(true), "2");

        Assert.True(cache.TryGet<Book>("/books/1", out var cached));
        Assert.Equal("2", cached.LastEventId);
    }

    // Two commands on the same subject may finish in any order, and the one that read less must
    // not replace the one that read more. Revisions are compared as numbers, not as text.
    [Fact]
    public void KeepsTheStateBuiltFromTheLaterEvent()
    {
        var cache = new StateCache(10);

        cache.Put("/books/42", _shape, new Book(true), "10");
        cache.Put("/books/42", _shape, new Book(false), "9");

        Assert.True(cache.TryGet<Book>("/books/42", out var cached));
        Assert.Equal(new Book(true), cached.State);
        Assert.Equal("10", cached.LastEventId);
    }

    [Fact]
    public void ReplacesTheCachedStateWithOneBuiltFromTheSameOrALaterEvent()
    {
        var cache = new StateCache(10);

        cache.Put("/books/42", _shape, new Book(false), "10");
        cache.Put("/books/42", _shape, new Book(true), "10");
        Assert.True(cache.TryGet<Book>("/books/42", out var same));
        Assert.Equal(new Book(true), same.State);

        cache.Put("/books/42", _shape, new Book(false), "12");
        Assert.True(cache.TryGet<Book>("/books/42", out var later));
        Assert.Equal(new Book(false), later.State);
        Assert.Equal("12", later.LastEventId);
    }

    [Fact]
    public void KeepsStatesOfDifferentTypesOnTheSameSubjectApart()
    {
        var cache = new StateCache(10);

        cache.Put("/books/42", _shape, new Book(true), "7");
        cache.Put("/books/42", Shape(new State<int>(0)), 3, "7");

        Assert.True(cache.TryGet<Book>("/books/42", out var book));
        Assert.True(cache.TryGet<int>("/books/42", out var count));
        Assert.Equal(new Book(true), book.State);
        Assert.Equal(3, count.State);
    }

    [Fact]
    public void CountsAStateOfAnotherTypeOnTheSameSubjectAsAnotherSubject()
    {
        var cache = new StateCache(1);

        cache.Put("/books/42", _shape, new Book(true), "7");
        cache.Put("/books/42", Shape(new State<int>(0)), 3, "7");

        Assert.False(cache.TryGet<Book>("/books/42", out _));
        Assert.True(cache.TryGet<int>("/books/42", out var count));
        Assert.Equal(3, count.State);
    }

    // A state of another shape is a different state of the same type, which the cache reports the
    // next time.
    [Fact]
    public void KeepsAStateOfAnotherShapeFromReplacingTheCachedOne()
    {
        var cache = new StateCache(10);
        var other = Shape(new State<Book>(new Book(true)));

        cache.Put("/books/42", _shape, new Book(false), "7");
        cache.Put("/books/42", other, new Book(true), "8");

        Assert.True(cache.TryGet<Book>("/books/42", out var cached));
        Assert.Same(_shape, cached.Shape);
        Assert.Equal("7", cached.LastEventId);
    }

    [Theory]
    [InlineData("is alike to itself", true)]
    [InlineData("is alike to one built alike", true)]
    [InlineData("differs by the initial value", false)]
    [InlineData("differs by the event types with rules", false)]
    [InlineData("differs by the ignored event types", false)]
    [InlineData("differs by the upcast event types", false)]
    [InlineData("differs by FromLatest", false)]
    public void IsAlikeOnlyIfEverythingThatCanBeSeenIsAlike(string change, bool isAlike)
    {
        var shape = new StateShape(new State<Book>(new Book(false)), new Book(false), ["acquired", "borrowed", "reviewed"], ["reviewed"], ["lent"], "acquired");
        var changed = change switch
        {
            "is alike to itself" => shape,
            "is alike to one built alike" => With(shape, ruleTypes: ["acquired", "borrowed", "reviewed"]),
            "differs by the initial value" => With(shape, initial: new Book(true)),
            "differs by the event types with rules" => With(shape, ruleTypes: ["acquired", "returned"]),

            // One state ignores what the other evolves by.
            "differs by the ignored event types" => With(shape, ignoredTypes: []),
            "differs by the upcast event types" => With(shape, upcastTypes: []),
            "differs by FromLatest" => With(shape, isFromLatestRemoved: true),
            _ => throw new ArgumentOutOfRangeException(nameof(change), change, "There is no such change."),
        };

        // The shapes are of two different states, so they are compared.
        Assert.Equal(isAlike, shape.IsAlike(With(changed, source: new State<Book>(new Book(false)))));
    }

    [Fact]
    public void IsAlikeToAShapeOfTheVerySameStateWithoutComparingAnything()
    {
        var shape = new StateShape(new State<Book>(new Book(false)), new Book(false), [], [], [], null);

        Assert.True(shape.IsAlike(With(shape, initial: new Book(true))));
    }

    // A Regex compares as Equals does, which only takes a Regex for equal to itself, so the copies
    // of the initial value differ, but the very same state is not compared at all.
    [Fact]
    public void IsAlikeForTheVerySameStateAlthoughTheCopiesOfItsInitialValueDiffer()
    {
        var state = new State<Pattern>(new Pattern(new Regex("a+"))).Clone(pattern => new Pattern(new Regex(pattern.Expression.ToString())));
        var alike = new State<Pattern>(new Pattern(new Regex("a+"))).Clone(pattern => new Pattern(new Regex(pattern.Expression.ToString())));

        Assert.True(state.Shape().IsAlike(state.Shape()));
        Assert.False(state.Shape().IsAlike(alike.Shape()));
    }

    [Fact]
    public void IsAlikeForStatesBuiltAlikeWhoseInitialValuesHoldADelegateOrANaN()
    {
        static State<Formatted> Build() => new(new Formatted(total => $"{total}", double.NaN));

        Assert.True(Build().Shape().IsAlike(Build().Shape()));
        Assert.False(Build().Shape().IsAlike(new State<Formatted>(new Formatted(null, double.NaN)).Shape()));
        Assert.False(Build().Shape().IsAlike(new State<Formatted>(new Formatted(total => $"{total}", 0)).Shape()));
    }

    [Fact]
    public void IsReadFromHowAStateIsBuilt()
    {
        var upcasters = new Upcasters().Upcast("io.architecturekit.test.lent", @event => [@event with { Type = BookBorrowed.EventType }]);
        var state = new State<Book>(new Book(false))
            .Evolve<BookBorrowed>((book, _) => book with { IsBorrowed = true })
            .Evolve<BookAcquired>((book, _) => book)
            .Ignore<BookReviewed>()
            .FromLatest<BookAcquired>()
            .UpcastWith(upcasters);

        var shape = state.Shape();

        Assert.Same(state, shape.Source);
        Assert.Equal(new Book(false), shape.Initial);
        Assert.Equal([BookAcquired.EventType, BookBorrowed.EventType, BookReviewed.EventType], shape.RuleTypes);
        Assert.Equal([BookReviewed.EventType], shape.IgnoredTypes);
        Assert.Equal(["io.architecturekit.test.lent"], shape.UpcastTypes);
        Assert.Equal(BookAcquired.EventType, shape.FromLatest);
    }

    [Fact]
    public void HoldsACopyOfTheInitialValue()
    {
        var state = new State<History>(new History([])).Clone(history => new History([.. history.Values]));

        Assert.IsType<History>(state.Shape().Initial).Values.Add(1);

        Assert.Empty(state.CopyOfInitial().Values);
    }

    private static StateShape Shape<TState>(State<TState> state) => state.Shape();

    private static StateShape With(
        StateShape shape,
        object? source = null,
        object? initial = null,
        IReadOnlyList<string>? ruleTypes = null,
        IReadOnlyList<string>? ignoredTypes = null,
        IReadOnlyList<string>? upcastTypes = null,
        bool isFromLatestRemoved = false)
    {
        return new StateShape(
            source ?? shape.Source,
            initial ?? shape.Initial,
            ruleTypes ?? shape.RuleTypes,
            ignoredTypes ?? shape.IgnoredTypes,
            upcastTypes ?? shape.UpcastTypes,
            isFromLatestRemoved ? null : shape.FromLatest);
    }

    public sealed record Book(bool IsBorrowed);

    public sealed record Pattern(Regex Expression);

    public sealed record Formatted(Func<int, string>? Format, double Mean);

    public sealed record History(List<int> Values);

    public sealed record BookAcquired : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.state-shape.book-acquired";
    }

    public sealed record BookBorrowed : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.state-shape.book-borrowed";
    }

    public sealed record BookReviewed : IEvent<BookReviewed>
    {
        public static string EventType => "io.architecturekit.test.state-shape.book-reviewed";
    }
}
