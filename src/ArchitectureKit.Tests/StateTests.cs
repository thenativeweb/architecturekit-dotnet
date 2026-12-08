using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class StateTests
{
    private const string State = "ArchitectureKit.Tests.StateTests.Book";

    [Fact]
    public void ReturnsTheInitialValueForAnEmptyHistory()
    {
        Assert.Equal(new Book("", null, 0), BookState().Replay());
    }

    [Fact]
    public void FoldsTheEventsInOrder()
    {
        var book = BookState().Replay(new BookAcquired("2001"), new BookBorrowed("jane"), new BookReturned(), new BookBorrowed("john"));

        Assert.Equal(new Book("2001", "john", 2), book);
    }

    [Fact]
    public void RefusesAnEventWithoutARule()
    {
        var exception = Assert.Throws<PermanentException>(() => BookState().Replay(new BookAcquired("2001"), new BookLost()));

        Assert.Equal($"The state '{State}' has no rule for the event type '{BookLost.EventType}'.", exception.Message);
    }

    [Fact]
    public void RefusesAnEventThatCannotBeWrittenAsJson()
    {
        var state = new State<double>(0).Evolve<Measured>((total, measured) => total + measured.Value);

        var exception = Assert.Throws<PermanentException>(() => state.Replay(new Measured(double.NaN)));

        Assert.Equal($"The data of an event of the type '{Measured.EventType}' cannot be written as JSON.", exception.Message);
        Assert.NotNull(exception.InnerException);
    }

    // The rule reads the data as the type it was registered for, as it reads a stored event, so
    // an event of another type with the same event type has to match it.
    [Fact]
    public void RefusesDataThatDoesNotMatchTheRule()
    {
        var exception = Assert.Throws<PermanentException>(() => BookState().Replay(new MisshapenBorrowed(42)));

        Assert.Equal($"The data of an event of the type '{BookBorrowed.EventType}' cannot be read.", exception.Message);
        Assert.IsAssignableFrom<JsonException>(exception.InnerException);
    }

    [Fact]
    public void RefusesAnEventThatDeclaresNoEventType()
    {
        var exception = Assert.Throws<PermanentException>(() => BookState().Replay(new Untyped()));

        Assert.Equal(
            "The type 'ArchitectureKit.Tests.StateTests.Untyped' declares no event type, since it does not implement IEvent<ArchitectureKit.Tests.StateTests.Untyped>.",
            exception.Message);
    }

    // A type that names another event as itself, without deriving from it, compiles, but declares
    // no event type of its own. Taking the one of the event it names would read and write it as an
    // event of a type it does not belong to.
    [Fact]
    public void RefusesAnEventThatNamesAnotherEventAsItself()
    {
        var exception = Assert.Throws<PermanentException>(() => BookState().Replay(new ForeignTyped("2001")));

        Assert.Equal(
            "The type 'ArchitectureKit.Tests.StateTests.ForeignTyped' declares no event type, since it does not implement IEvent<ArchitectureKit.Tests.StateTests.ForeignTyped>.",
            exception.Message);
    }

    // An event without an event type can never be written, so it is refused before it gets as far
    // as the database.
    [Fact]
    public void RefusesAnEventThatDeclaresAnEventTypeThatIsNullOrEmpty()
    {
        var withNull = Assert.Throws<PermanentException>(() => BookState().Replay(new NullTyped()));
        var withEmpty = Assert.Throws<PermanentException>(() => BookState().Replay(new EmptyTyped()));

        Assert.Equal("The type 'ArchitectureKit.Tests.StateTests.NullTyped' declares an event type that is null.", withNull.Message);
        Assert.Equal("The type 'ArchitectureKit.Tests.StateTests.EmptyTyped' declares an event type that is empty.", withEmpty.Message);
    }

    // A class that derives from an event inherits its event type, as it would in C#.
    [Fact]
    public void TakesTheEventTypeOfADerivedEventFromItsBaseClass()
    {
        var state = new State<string>("").Evolve<Remark>((_, remark) => remark.Text);

        Assert.Equal("A classic.", state.Replay(new SignedRemark("A classic.", "jane")));
    }

    [Fact]
    public void LetsAnExceptionOfARulePassUnchanged()
    {
        var cause = new InvalidOperationException("The rule failed.");
        var state = new State<int>(0).Evolve<BookAcquired>((_, _) => throw cause);

        Assert.Same(cause, Assert.Throws<InvalidOperationException>(() => state.Replay(new BookAcquired("2001"))));
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesAHistoryWithAnEventThatIsNull()
    {
        var exception = Assert.Throws<ArgumentException>(() => BookState().Replay(new BookAcquired("2001"), null!));

        Assert.Equal("history", exception.ParamName);
        Assert.Equal(new ArgumentException("The history holds an event that is null.", "history").Message, exception.Message);
    }

    [Fact]
    public void IsBuiltInAChain()
    {
        var state = new State<Book>(new Book("", null, 0));

        Assert.Same(state, state.Evolve<BookAcquired>((book, _) => book));
        Assert.Same(state, state.Ignore<BookRemarked>());
        Assert.Same(state, state.FromLatest<BookAcquired>());
        Assert.Same(state, state.UpcastWith(new Upcasters()));
        Assert.Same(state, state.Clone(book => book));
    }

    // Registering the same event type twice is a mistake in the code, which would otherwise replace
    // a rule without notice.
    [Fact]
    public void RefusesASecondRuleForTheSameEventType()
    {
        var message = $"The event type '{BookAcquired.EventType}' already has a rule on this state.";

        var evolved = new State<int>(0).Evolve<BookAcquired>((count, _) => count + 1);
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => evolved.Evolve<BookAcquired>((count, _) => count)).Message);
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => evolved.Ignore<BookAcquired>()).Message);

        var ignored = new State<int>(0).Ignore<BookAcquired>();
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => ignored.Evolve<BookAcquired>((count, _) => count)).Message);
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => ignored.Ignore<BookAcquired>()).Message);
    }

    // Two types with the same event type would read the same stored events in two ways.
    [Fact]
    public void RefusesARuleForAnotherTypeWithTheSameEventType()
    {
        var message = $"The event type '{BookBorrowed.EventType}' already has a rule on this state.";
        var state = new State<int>(0).Evolve<BookBorrowed>((count, _) => count + 1);

        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => state.Evolve<MisshapenBorrowed>((count, _) => count)).Message);
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => state.Ignore<MisshapenBorrowed>()).Message);
    }

    [Fact]
    public void CollectsTheSchemaOfEveryEventInTheOrderOfTheRules()
    {
        Assert.Equal(
            [BookAcquired.EventType, BookBorrowed.EventType, BookReturned.EventType, BookRemarked.EventType],
            BookState().Schemas.Select(schema => schema.EventType));
        Assert.True(JsonNode.DeepEquals(EventSchema.Of<BookAcquired>().Schema, BookState().Schemas[0].Schema));
    }

    [Fact]
    public void HandsOutSchemasThatBelongToTheCaller()
    {
        var state = BookState();

        state.Schemas[0].Schema["tampered"] = true;

        Assert.True(JsonNode.DeepEquals(EventSchema.Of<BookAcquired>().Schema, state.Schemas[0].Schema));
    }

    [Fact]
    public void TellsWhetherItHasARuleForAnEventType()
    {
        var state = BookState().UpcastWith(new Upcasters().Upcast("io.architecturekit.test.book-acquired.v0", @event => [@event]));

        Assert.True(state.HasRule(BookAcquired.EventType));
        Assert.True(state.HasRule(BookRemarked.EventType));
        Assert.False(state.HasRule(BookLost.EventType));

        // A decider returns events of current types, so an older type that only an upcaster knows
        // has no rule.
        Assert.False(state.HasRule("io.architecturekit.test.book-acquired.v0"));
    }

    [Fact]
    public void TakesAnIgnoredEventWithoutChanging()
    {
        var book = BookState().Replay(new BookAcquired("2001"), new BookRemarked("A classic."));

        Assert.Equal(new Book("2001", null, 0), book);
    }

    [Fact]
    public void DoesNotReadTheDataOfAnIgnoredEvent()
    {
        var book = BookState().ReplayStored(
            Stored(BookAcquired.EventType, """{"title":"2001"}"""),
            Stored(BookRemarked.EventType, """{"remark":42}"""));

        Assert.Equal(new Book("2001", null, 0), book);
    }

    [Fact]
    public void StartsFromTheLatestEventOfTheTypeItIsToldTo()
    {
        var state = CounterState().FromLatest<Counted>();

        Assert.Equal(new Counter(11, 2), state.Replay(new Increased(), new Counted(5), new Increased(), new Counted(10), new Increased()));
        Assert.Equal(
            new Counter(11, 2),
            state.ReplayStored(
                Stored(Increased.EventType, "{}"),
                Stored(Counted.EventType, """{"count":5}"""),
                Stored(Counted.EventType, """{"count":10}"""),
                Stored(Increased.EventType, "{}")));
    }

    [Fact]
    public void ReplaysEverythingIfThereIsNoEventOfTheTypeToStartFrom()
    {
        var state = CounterState().FromLatest<Counted>();

        Assert.Equal(new Counter(2, 2), state.Replay(new Increased(), new Increased()));
        Assert.Equal(new Counter(2, 2), state.ReplayStored(Stored(Increased.EventType, "{}"), Stored(Increased.EventType, "{}")));
    }

    [Fact]
    public void RefusesToStartFromAnEventTypeWithoutAnEvolveRule()
    {
        var state = new State<Book>(new Book("", null, 0)).Ignore<BookRemarked>();

        Assert.Equal(
            $"The event type '{BookAcquired.EventType}' has no Evolve rule on this state.",
            Assert.Throws<InvalidOperationException>(() => state.FromLatest<BookAcquired>()).Message);
        Assert.Equal(
            $"The event type '{BookRemarked.EventType}' has no Evolve rule on this state.",
            Assert.Throws<InvalidOperationException>(() => state.FromLatest<BookRemarked>()).Message);
    }

    [Fact]
    public void RefusesToStartFromASecondEventType()
    {
        var state = CounterState().FromLatest<Counted>();

        Assert.Equal(
            $"This state already starts from the latest event of the type '{Counted.EventType}'.",
            Assert.Throws<InvalidOperationException>(() => state.FromLatest<Increased>()).Message);
    }

    [Fact]
    public void RunsTheUpcastersOnTheStoredEvents()
    {
        var state = BookState().UpcastWith(BookUpcasters());

        var book = state.ReplayStored(
            Stored("io.architecturekit.test.book-acquired.v0", """{"name":"2001"}"""),
            Stored(BookBorrowed.EventType, """{"reader":"jane"}"""));

        Assert.Equal(new Book("2001", "jane", 1), book);
    }

    [Fact]
    public void AppliesEveryEventAnUpcasterSplitsOneInto()
    {
        var state = BookState().UpcastWith(new Upcasters().Upcast("io.architecturekit.test.book-acquired-and-borrowed", @event =>
        [
            @event with { Type = BookAcquired.EventType, Data = new JsonObject { ["title"] = "2001" } },
            @event with { Type = BookBorrowed.EventType, Data = new JsonObject { ["reader"] = "jane" } },
        ]));

        var book = state.ReplayStored(Stored("io.architecturekit.test.book-acquired-and-borrowed", "{}"));

        Assert.Equal(new Book("2001", "jane", 1), book);
    }

    [Fact]
    public void ReportsTheFailureOfAnUpcasterAsPermanent()
    {
        var state = BookState().UpcastWith(BookUpcasters());

        var exception = Assert.Throws<PermanentException>(() => state.ReplayStored(Stored("io.architecturekit.test.book-acquired.v0", "{}")));

        Assert.Equal("Upcasting the event type 'io.architecturekit.test.book-acquired.v0' failed.", exception.Message);
    }

    [Fact]
    public void RefusesAStoredEventWithoutARule()
    {
        var exception = Assert.Throws<PermanentException>(() => BookState().ReplayStored(Stored(BookLost.EventType, "{}")));

        Assert.Equal($"The state '{State}' has no rule for the event type '{BookLost.EventType}'.", exception.Message);
    }

    [Fact]
    public void RefusesStoredDataThatDoesNotMatchTheRule()
    {
        var exception = Assert.Throws<PermanentException>(() => BookState().ReplayStored(Stored(BookBorrowed.EventType, """{"reader":42}""")));

        Assert.Equal($"The data of an event of the type '{BookBorrowed.EventType}' cannot be read.", exception.Message);
    }

    // Upcasting belongs to the event types rather than to whoever reads them, so every state that
    // refers to the same set sees the same events.
    [Fact]
    public void SharesUpcastersWithOtherStates()
    {
        var upcasters = BookUpcasters();
        var book = BookState().UpcastWith(upcasters);
        var titles = new State<ImmutableList<string>>([])
            .Evolve<BookAcquired>((current, acquired) => current.Add(acquired.Title))
            .UpcastWith(upcasters);

        var stored = Stored("io.architecturekit.test.book-acquired.v0", """{"name":"2001"}""");

        Assert.Equal("2001", book.ReplayStored(stored).Title);
        Assert.Equal(["2001"], titles.ReplayStored(stored));
    }

    [Fact]
    public void RefusesASecondSetOfUpcasters()
    {
        var state = BookState().UpcastWith(new Upcasters());

        Assert.Equal(
            "This state already has a set of upcasters.",
            Assert.Throws<InvalidOperationException>(() => state.UpcastWith(new Upcasters())).Message);
    }

    [Fact]
    public void RefusesASecondCloneFunction()
    {
        var state = ShelfState();

        Assert.Equal(
            "This state already has a Clone function.",
            Assert.Throws<InvalidOperationException>(() => state.Clone(shelf => shelf)).Message);
    }

    [Fact]
    public void DoesNotChangeTheInitialValue()
    {
        var initial = new Shelf([]);
        var state = ShelfState(initial);

        Assert.Equal(["2001"], state.Replay(new BookAcquired("2001")).Titles);
        Assert.Equal(["2001"], state.ReplayStored(Stored(BookAcquired.EventType, """{"title":"2001"}""")).Titles);
        Assert.Empty(initial.Titles);
    }

    [Fact]
    public async Task DoesNotChangeTheInitialValueInReplaysAtTheSameTime()
    {
        var initial = new Shelf([]);
        var state = ShelfState(initial);

        var replays = Enumerable.Range(0, 32).Select(index => Task.Run(() => state.Replay(new BookAcquired($"{index}"))));
        var shelves = await Task.WhenAll(replays);

        Assert.All(shelves, shelf => Assert.Single(shelf.Titles));
        Assert.Empty(initial.Titles);
    }

    [Fact]
    public void CopiesTheInitialValueWithTheCloneFunction()
    {
        var copies = 0;
        var state = new State<Shelf>(new Shelf([]))
            .Evolve<BookAcquired>((shelf, acquired) => shelf)
            .Clone(shelf =>
            {
                copies++;

                return shelf with { Titles = [.. shelf.Titles] };
            });

        state.Replay();

        Assert.Equal(1, copies);
    }

    [Fact]
    public void RefusesAnInitialValueThatSharesDataWithoutACloneFunction()
    {
        var state = new State<Shelf>(new Shelf([])).Evolve<BookAcquired>((shelf, _) => shelf);
        var message = "The initial value of the state 'ArchitectureKit.Tests.StateTests.Shelf' holds data that can be changed, so the state needs a Clone function to start every read from a copy of it.";

        Assert.Equal(message, Assert.Throws<PermanentException>(() => state.Replay()).Message);
        Assert.Equal(message, Assert.Throws<PermanentException>(() => state.ReplayStored()).Message);
    }

    [Fact]
    public void NeedsNoCloneFunctionForAnInitialValueThatSharesNothing()
    {
        var withoutTitles = new State<OptionalShelf>(new OptionalShelf(null)).Evolve<BookAcquired>((shelf, acquired) => new OptionalShelf([acquired.Title]));
        var withoutRoom = new State<ArrayShelf>(new ArrayShelf([])).Evolve<BookAcquired>((shelf, acquired) => new ArrayShelf([.. shelf.Titles, acquired.Title]));

        Assert.Equal(["2001"], withoutTitles.Replay(new BookAcquired("2001")).Titles);
        Assert.Equal(["2001"], withoutRoom.Replay(new BookAcquired("2001")).Titles);
    }

    [Fact]
    public void NeedsACloneFunctionForAnArrayWithElements()
    {
        var state = new State<ArrayShelf>(new ArrayShelf(["2001"])).Evolve<BookAcquired>((shelf, _) => shelf);

        Assert.Throws<PermanentException>(() => state.Replay());
    }

    [Fact]
    public void StepsThroughTheSameStatesAsReplay()
    {
        IEvent[] history = [new BookAcquired("2001"), new BookBorrowed("jane"), new BookReturned(), new BookRemarked("A classic.")];
        var state = BookState();

        var current = state.Replay();
        for (var index = 0; index < history.Length; index++)
        {
            current = state.Step(current, history[index]);

            Assert.Equal(state.Replay(history[..(index + 1)]), current);
        }
    }

    [Fact]
    public void LeavesTheStateItStepsFromUnchanged()
    {
        var state = ShelfState();
        var before = state.Replay(new BookAcquired("2001"));

        var after = state.Step(before, new BookAcquired("2010"));

        Assert.Equal(["2001"], before.Titles);
        Assert.Equal(["2001", "2010"], after.Titles);
    }

    [Fact]
    public void LeavesTheStateItStepsFromUnchangedIfTheEventFails()
    {
        var state = ShelfState();
        var before = state.Replay(new BookAcquired("2001"));

        Assert.Throws<PermanentException>(() => state.Step(before, new BookLost()));

        Assert.Equal(["2001"], before.Titles);
    }

    [Fact]
    public void RefusesToStepByAnEventThatCannotBeWrittenAsJson()
    {
        var state = new State<double>(0).Evolve<Measured>((total, measured) => total + measured.Value);

        var exception = Assert.Throws<PermanentException>(() => state.Step(1, new Measured(double.NaN)));

        Assert.Equal($"The data of an event of the type '{Measured.EventType}' cannot be written as JSON.", exception.Message);
        Assert.NotNull(exception.InnerException);
    }

    [Fact]
    public void RefusesToStepAStateThatItCannotCopy()
    {
        var state = new State<Shelf>(new Shelf([])).Evolve<BookAcquired>((shelf, acquired) => new Shelf([acquired.Title]));

        var exception = Assert.Throws<PermanentException>(() => state.Step(new Shelf(["2001"]), new BookAcquired("2010")));

        Assert.Equal(
            "The state 'ArchitectureKit.Tests.StateTests.Shelf' can hold data that can be changed, so it needs a Clone function to be stepped without changing the given state.",
            exception.Message);
    }

    // The rule changes the shelf in place, which a step without a copy would do to the given one.
    [Fact]
    public void RefusesToStepAStateThatItCannotCopyByAStoredEventAndLeavesItUnchanged()
    {
        var state = new State<Shelf>(new Shelf([])).Evolve<BookAcquired>((shelf, acquired) =>
        {
            shelf.Titles.Add(acquired.Title);

            return shelf;
        });
        var before = new Shelf(["2001"]);

        var exception = Assert.Throws<PermanentException>(() => state.StepStored(before, Stored(BookAcquired.EventType, """{"title":"2010"}""")));

        Assert.Equal(
            "The state 'ArchitectureKit.Tests.StateTests.Shelf' can hold data that can be changed, so it needs a Clone function to be stepped without changing the given state.",
            exception.Message);
        Assert.Equal(["2001"], before.Titles);
    }

    [Fact]
    public void StepsByAStoredEventRunningTheUpcasters()
    {
        var state = BookState().UpcastWith(BookUpcasters().Upcast("io.architecturekit.test.book-acquired-and-borrowed", @event =>
        [
            @event with { Type = BookAcquired.EventType, Data = new JsonObject { ["title"] = "2001" } },
            @event with { Type = BookBorrowed.EventType, Data = new JsonObject { ["reader"] = "jane" } },
        ]));

        Assert.Equal(new Book("2001", null, 0), state.StepStored(state.Replay(), Stored("io.architecturekit.test.book-acquired.v0", """{"name":"2001"}""")));
        Assert.Equal(new Book("2001", "jane", 1), state.StepStored(state.Replay(), Stored("io.architecturekit.test.book-acquired-and-borrowed", "{}")));
    }

    [Fact]
    public void LeavesTheStateItStepsFromByAStoredEventUnchanged()
    {
        var state = ShelfState();
        var before = state.Replay(new BookAcquired("2001"));

        var after = state.StepStored(before, Stored(BookAcquired.EventType, """{"title":"2010"}"""));

        Assert.Equal(["2001"], before.Titles);
        Assert.Equal(["2001", "2010"], after.Titles);
    }

    [Fact]
    public void LeavesTheStateItStepsFromByAStoredEventUnchangedIfTheEventFails()
    {
        var state = ShelfState();
        var before = state.Replay(new BookAcquired("2001"));

        var withoutRule = Assert.Throws<PermanentException>(() => state.StepStored(before, Stored(BookLost.EventType, "{}")));
        var unreadable = Assert.Throws<PermanentException>(() => state.StepStored(before, Stored(BookAcquired.EventType, """{"title":42}""")));

        Assert.Equal($"The state 'ArchitectureKit.Tests.StateTests.Shelf' has no rule for the event type '{BookLost.EventType}'.", withoutRule.Message);
        Assert.Equal($"The data of an event of the type '{BookAcquired.EventType}' cannot be read.", unreadable.Message);
        Assert.Equal(["2001"], before.Titles);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        var state = BookState();

        Assert.Throws<ArgumentNullException>(() => state.Evolve<BookLost>(null!));
        Assert.Throws<ArgumentNullException>(() => state.UpcastWith(null!));
        Assert.Throws<ArgumentNullException>(() => state.Clone(null!));
        Assert.Throws<ArgumentNullException>(() => state.HasRule(null!));
        Assert.Throws<ArgumentNullException>(() => state.Replay(null!));
        Assert.Throws<ArgumentNullException>(() => state.ReplayStored(null!));
        Assert.Throws<ArgumentNullException>(() => state.Step(state.Replay(), null!));
        Assert.Throws<ArgumentNullException>(() => state.StepStored(state.Replay(), null!));
    }

    private static State<Book> BookState() =>
        new State<Book>(new Book("", null, 0))
            .Evolve<BookAcquired>((book, acquired) => book with { Title = acquired.Title })
            .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader, Loans = book.Loans + 1 })
            .Evolve<BookReturned>((book, _) => book with { Reader = null })
            .Ignore<BookRemarked>();

    // Version 0 of book-acquired named the title "name", and every other version calls it "title".
    private static Upcasters BookUpcasters() =>
        new Upcasters().Upcast("io.architecturekit.test.book-acquired.v0", @event =>
        [
            @event with
            {
                Type = BookAcquired.EventType,
                Data = new JsonObject { ["title"] = @event.Data["name"]?.GetValue<string>() ?? throw new InvalidOperationException("The name is missing.") },
            },
        ]);

    private static State<Counter> CounterState() =>
        new State<Counter>(new Counter(0, 0))
            .Evolve<Increased>((counter, _) => new Counter(counter.Count + 1, counter.Seen + 1))
            .Evolve<Counted>((counter, counted) => new Counter(counted.Count, counter.Seen + 1));

    // A shelf holds a list, which a rule changes in place, so the state needs a Clone function.
    private static State<Shelf> ShelfState(Shelf? initial = null) =>
        new State<Shelf>(initial ?? new Shelf([]))
            .Evolve<BookAcquired>((shelf, acquired) =>
            {
                shelf.Titles.Add(acquired.Title);

                return shelf;
            })
            .Clone(shelf => shelf with { Titles = [.. shelf.Titles] });

    private static Event Stored(string type, string data) =>
        EventSourcingDbModelFactory.Event(
            id: "0",
            time: DateTimeOffset.UnixEpoch,
            source: "https://test.architecturekit.io",
            subject: "/books/42",
            type: type,
            data: JsonSerializer.Deserialize<JsonElement>(data));

    public sealed record Book(string Title, string? Reader, int Loans);

    public sealed record Counter(int Count, int Seen);

    public sealed record Shelf(List<string> Titles);

    public sealed record OptionalShelf(List<string>? Titles);

    public sealed record ArrayShelf(string[] Titles);

    public sealed record BookAcquired(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.book-acquired";
    }

    public sealed record BookBorrowed(string Reader) : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.book-borrowed";
    }

    public sealed record MisshapenBorrowed(int Reader) : IEvent<MisshapenBorrowed>
    {
        public static string EventType => BookBorrowed.EventType;
    }

    public sealed record BookReturned : IEvent<BookReturned>
    {
        public static string EventType => "io.architecturekit.test.book-returned";
    }

    public sealed record BookRemarked(string Remark) : IEvent<BookRemarked>
    {
        public static string EventType => "io.architecturekit.test.book-remarked";
    }

    public sealed record BookLost : IEvent<BookLost>
    {
        public static string EventType => "io.architecturekit.test.book-lost";
    }

    public sealed record Untyped : IEvent;

    // The null-forgiving operator passes what an event without nullable reference types can declare.
    public sealed record NullTyped : IEvent<NullTyped>
    {
        public static string EventType => null!;
    }

    public sealed record EmptyTyped : IEvent<EmptyTyped>
    {
        public static string EventType => "";
    }

    // Names BookAcquired as itself, without deriving from it, and has the same shape, so that only
    // its type tells it apart.
    public sealed record ForeignTyped(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.foreign-typed";
    }

    public record Remark(string Text) : IEvent<Remark>
    {
        public static string EventType => "io.architecturekit.test.remark";
    }

    public sealed record SignedRemark(string Text, string Author) : Remark(Text);

    public sealed record Increased : IEvent<Increased>
    {
        public static string EventType => "io.architecturekit.test.increased";
    }

    public sealed record Counted(int Count) : IEvent<Counted>
    {
        public static string EventType => "io.architecturekit.test.counted";
    }

    public sealed record Measured(double Value) : IEvent<Measured>
    {
        public static string EventType => "io.architecturekit.test.measured";
    }
}
