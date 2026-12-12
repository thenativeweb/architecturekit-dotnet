using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;
using DatabasePrecondition = EventSourcingDb.Types.Precondition;

namespace ArchitectureKit.Tests;

public class ExecuteTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private static readonly State<Book> _bookState =
        new State<Book>(new Book(null, null))
            .Evolve<BookAcquired>((book, acquired) => book with { Title = acquired.Title })
            .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader })
            .Ignore<BookRemarked>();

    private static readonly Decider<AcquireBook, Book> _acquireBook =
        Decider.For(_bookState, (AcquireBook command, Book _) => [new BookAcquired(command.Title)]);

    private static readonly Decider<BorrowBook, Book> _borrowBook =
        Decider.For(_bookState, (BorrowBook command, Book book) =>
            book.Reader is null
                ? [new BookBorrowed(command.Reader)]
                : throw new DomainException($"The book is already borrowed by {book.Reader}."));

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        var store = new Store(database.Client, Source);

        Assert.Throws<ArgumentNullException>(() => { _ = store.ExecuteAsync<AcquireBook, Book>(null!, Acquire("/books/42"), TestContext.Current.CancellationToken); });
        Assert.Throws<ArgumentNullException>(() => { _ = store.ExecuteAsync(_acquireBook, null!, TestContext.Current.CancellationToken); });
    }

    // A decider that is null is a mistake of the caller, which is reported before a mistake of the
    // command, here one without preconditions.
    [Fact]
    public void RefusesADeciderThatIsNullBeforeCheckingTheCommand()
    {
        var store = new Store(database.Client, Source);

        var exception = Assert.Throws<ArgumentNullException>(() => { _ = store.ExecuteAsync<AcquireBook, Book>(null!, new AcquireBook("/books/42", "2001", []), TestContext.Current.CancellationToken); });

        Assert.Equal("decider", exception.ParamName);
    }

    [Fact]
    public async Task WritesEventsAndReturnsThem()
    {
        var subject = UniqueNames.Subject("book");

        var written = await new Store(database.Client, Source).ExecuteAsync(_acquireBook, Acquire(subject, "2001 - A Space Odyssey"), TestContext.Current.CancellationToken);

        var @event = Assert.Single(written);
        Assert.Equal(subject, @event.Subject);
        Assert.Equal(BookAcquired.EventType, @event.Type);
        Assert.Equal(Source, @event.Source);
        Assert.Equal(new BookAcquired("2001 - A Space Odyssey"), @event.Data.Deserialize<BookAcquired>(JsonFormat.Options));
        Assert.Equal([@event.Id], await ReadIdsAsync(subject));
    }

    [Fact]
    public async Task AppendsToAnExistingSubject()
    {
        var subject = UniqueNames.Subject("book");
        var store = new Store(database.Client, Source);

        await store.ExecuteAsync(_acquireBook, Acquire(subject, "2001 - A Space Odyssey"), TestContext.Current.CancellationToken);
        await store.ExecuteAsync(_borrowBook, Borrow(subject, "jane"), TestContext.Current.CancellationToken);

        Assert.Equal(new Book("2001 - A Space Odyssey", "jane"), await store.LoadAsync(_bookState, subject, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task LetsTheExceptionOfTheDeciderPassUnchangedWithoutWriting()
    {
        var subject = UniqueNames.Subject("book");
        var store = new Store(database.Client, Source);
        await store.ExecuteAsync(_borrowBook, Borrow(subject, "jane"), TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<DomainException>(() => store.ExecuteAsync(_borrowBook, Borrow(subject, "john"), TestContext.Current.CancellationToken));

        Assert.Equal("The book is already borrowed by jane.", exception.Message);
        Assert.Single(await ReadIdsAsync(subject));
    }

    [Fact]
    public async Task WritesNothingWhenTheDeciderDecidesOnNoEvents()
    {
        var subject = UniqueNames.Subject("book");
        var decider = Decider.For(_bookState, (AcquireBook _, Book _) => []);

        var written = await new Store(database.Client, Source).ExecuteAsync(decider, Acquire(subject), TestContext.Current.CancellationToken);

        Assert.Empty(written);
        Assert.Empty(await ReadIdsAsync(subject));
    }

    // A decision without events is no decision on events, and the decide function of a caller
    // without nullable reference types may say so with null.
    [Fact]
    public async Task WritesNothingWhenTheDeciderDecidesOnNull()
    {
        var subject = UniqueNames.Subject("book");
        var decider = Decider.For(_bookState, (AcquireBook _, Book _) => (IReadOnlyList<IEvent>)null!);

        var written = await new Store(database.Client, Source).ExecuteAsync(decider, Acquire(subject), TestContext.Current.CancellationToken);

        Assert.Empty(written);
        Assert.Empty(await ReadIdsAsync(subject));
    }

    [Fact]
    public async Task AppendsBlindlyWhenUnconditional()
    {
        var subject = UniqueNames.Subject("book");
        var store = new Store(database.Client, Source);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(index =>
            store.ExecuteAsync(_acquireBook, Acquire(subject, $"Volume {index}"), TestContext.Current.CancellationToken)));

        Assert.Equal(4, (await ReadIdsAsync(subject)).Count);
    }

    [Fact]
    public async Task AdmitsOnlyOneWithAPristinePrecondition()
    {
        var subject = UniqueNames.Subject("book");
        var store = new Store(database.Client, Source);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(async index =>
        {
            try
            {
                await store.ExecuteAsync(_acquireBook, Acquire(subject, $"Volume {index}", Precondition.OnPristineSubject(subject)), TestContext.Current.CancellationToken);
                return "written";
            }
            catch (ConflictException)
            {
                return "conflict";
            }
        }));

        Assert.Equal(1, outcomes.Count(outcome => outcome == "written"));
        Assert.Equal(7, outcomes.Count(outcome => outcome == "conflict"));
    }

    [Fact]
    public async Task DetectsStaleReadsWithARevisionPrecondition()
    {
        var subject = UniqueNames.Subject("book");
        var store = new Store(database.Client, Source);
        var first = await store.ExecuteAsync(_acquireBook, Acquire(subject, "2001 - A Space Odyssey"), TestContext.Current.CancellationToken);
        await store.ExecuteAsync(_acquireBook, Acquire(subject, "2010 - Odyssey Two"), TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<ConflictException>(() =>
            store.ExecuteAsync(_acquireBook, Acquire(subject, "2061 - Odyssey Three", Precondition.OnEventId(subject, first[0].Id)), TestContext.Current.CancellationToken));

        Assert.IsAssignableFrom<TransientException>(exception);
    }

    // A pristine subject is neither populated nor on any event, not even on the first one.
    [Theory]
    [InlineData("OnPopulatedSubject")]
    [InlineData("OnEventId")]
    public async Task ConflictsOnAPristineSubjectWithAPreconditionThatNeedsAnEvent(string kind)
    {
        var subject = UniqueNames.Subject("book");
        var precondition = kind == "OnPopulatedSubject" ? Precondition.OnPopulatedSubject(subject) : Precondition.OnEventId(subject, "0");

        await Assert.ThrowsAsync<ConflictException>(() => new Store(database.Client, Source).ExecuteAsync(_acquireBook, Acquire(subject, "2001 - A Space Odyssey", precondition), TestContext.Current.CancellationToken));

        Assert.Empty(await ReadIdsAsync(subject));
    }

    [Fact]
    public async Task WritesIfNothingChangedSinceTheStateWasRead()
    {
        var subject = UniqueNames.Subject("book");
        var store = new Store(database.Client, Source);

        await store.ExecuteAsync(_acquireBook, Acquire(subject, "2001 - A Space Odyssey", Precondition.OnStateRead()), TestContext.Current.CancellationToken);
        await store.ExecuteAsync(_borrowBook, Borrow(subject, "jane"), TestContext.Current.CancellationToken);

        Assert.Equal(new Book("2001 - A Space Odyssey", "jane"), await store.LoadAsync(_bookState, subject, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("pristine")]
    [InlineData("populated")]
    [InlineData("from the latest event")]
    [InlineData("populated, with a state cache")]
    public async Task ConflictsIfSomeoneWroteInBetween(string kind)
    {
        var subject = UniqueNames.Subject("book");

        // The first command leaves the state in the cache, which the second one starts from.
        var store = kind == "populated, with a state cache"
            ? new Store(database.Client, Source, new StoreOptions { MaxCachedSubjects = 10 })
            : new Store(database.Client, Source);
        if (kind != "pristine")
        {
            await store.ExecuteAsync(_acquireBook, Acquire(subject, "2001 - A Space Odyssey"), TestContext.Current.CancellationToken);
        }

        var state = kind == "from the latest event"
            ? new State<Book>(new Book(null, null))
                .Evolve<BookAcquired>((book, acquired) => book with { Title = acquired.Title })
                .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader })
                .FromLatest<BookAcquired>()
            : _bookState;
        var interfering = Decider.For(state, async (BorrowBook command, Book _, CancellationToken cancellationToken) =>
        {
            await WriteAsync(subject, new BookRemarked("Someone else was faster."));
            return (IReadOnlyList<IEvent>)[new BookBorrowed(command.Reader)];
        });

        await Assert.ThrowsAsync<ConflictException>(() => store.ExecuteAsync(interfering, Borrow(subject, "jane"), TestContext.Current.CancellationToken));
    }

    // The state has no rule for the shelving, so reading it would fail the command, which starting
    // from the latest acquisition never does.
    [Fact]
    public async Task ReadsFromTheLatestEventOfThatType()
    {
        var subject = UniqueNames.Subject("book");
        var store = new Store(database.Client, Source);
        await WriteAsync(subject, new BookShelved("A1"), new BookAcquired("2001 - A Space Odyssey"));

        await Assert.ThrowsAsync<PermanentException>(() => store.ExecuteAsync(_borrowBook, Borrow(subject, "jane"), TestContext.Current.CancellationToken));
        var written = await store.ExecuteAsync(BorrowBookFromTheLatestAcquisition(), Borrow(subject, "jane"), TestContext.Current.CancellationToken);

        Assert.Equal(BookBorrowed.EventType, Assert.Single(written).Type);
    }

    // The book is borrowed, so it cannot be borrowed again. Reading nothing would see a book that is
    // not borrowed, and let the command pass.
    [Fact]
    public async Task ReadsEverythingIfTheTypeToStartFromIsMissing()
    {
        var subject = UniqueNames.Subject("book");
        await WriteAsync(subject, new BookBorrowed("jane"));

        var exception = await Assert.ThrowsAsync<DomainException>(() => new Store(database.Client, Source).ExecuteAsync(BorrowBookFromTheLatestAcquisition(), Borrow(subject, "john"), TestContext.Current.CancellationToken));

        Assert.Equal("The book is already borrowed by jane.", exception.Message);
    }

    [Fact]
    public async Task AdmitsOnlyOneOfConcurrentCommandsOnTheStateRead()
    {
        var subject = UniqueNames.Subject("book");
        var store = new Store(database.Client, Source);
        var arrived = 0;
        var haveAllArrived = new TaskCompletionSource();
        var decider = Decider.For(_bookState, async (BorrowBook command, Book _, CancellationToken cancellationToken) =>
        {
            if (Interlocked.Increment(ref arrived) == 4)
            {
                haveAllArrived.SetResult();
            }

            await haveAllArrived.Task;
            return (IReadOnlyList<IEvent>)[new BookBorrowed(command.Reader)];
        });

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 4).Select(async index =>
        {
            try
            {
                await store.ExecuteAsync(decider, Borrow(subject, $"reader {index}"), TestContext.Current.CancellationToken);
                return "written";
            }
            catch (ConflictException)
            {
                return "conflict";
            }
        }));

        Assert.Equal(1, outcomes.Count(outcome => outcome == "written"));
    }

    [Fact]
    public async Task CombinesTheStateReadWithARevisionOfTheCaller()
    {
        var subject = UniqueNames.Subject("book");
        var store = new Store(database.Client, Source);
        var first = await store.ExecuteAsync(_acquireBook, Acquire(subject, "2001 - A Space Odyssey"), TestContext.Current.CancellationToken);

        await store.ExecuteAsync(
            _borrowBook,
            Borrow(subject, "jane", Precondition.Require(DatabasePrecondition.IsSubjectOnEventIdPrecondition(subject, first[0].Id)), Precondition.OnStateRead()),
            TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<ConflictException>(() => store.ExecuteAsync(
            Decider.For(_bookState, (BorrowBook command, Book _) => [new BookBorrowed(command.Reader)]),
            Borrow(subject, "john", Precondition.Require(DatabasePrecondition.IsSubjectOnEventIdPrecondition(subject, first[0].Id)), Precondition.OnStateRead()),
            TestContext.Current.CancellationToken));
    }

    // Require hands the precondition of the client to the database as it is, so the kit does not
    // look at its ID, and the database refuses it as a malformed request.
    [Fact]
    public async Task LeavesTheIdOfARequiredPreconditionToTheDatabase()
    {
        var subject = UniqueNames.Subject("book");
        var command = Acquire(subject, "2001 - A Space Odyssey", Precondition.Require(DatabasePrecondition.IsSubjectOnEventIdPrecondition(subject, "abc")));
        Precondition.Check(command);

        await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).ExecuteAsync(_acquireBook, command, TestContext.Current.CancellationToken));

        Assert.Empty(await ReadIdsAsync(subject));
    }

    [Fact]
    public async Task FailsOnAStoredEventTypeWithoutARule()
    {
        var subject = UniqueNames.Subject("book");
        await database.Client.WriteEventsAsync(
            [new EventCandidate(Source, subject, "io.architecturekit.test.execute.book-unknown", JsonSerializer.SerializeToElement(new { }))],
            token: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).ExecuteAsync(_acquireBook, Acquire(subject), TestContext.Current.CancellationToken));

        Assert.Contains("'io.architecturekit.test.execute.book-unknown'", exception.Message, StringComparison.Ordinal);
    }

    // The events are written to the subject that the same state reads for the next command, so an
    // event without a rule would leave a subject that the state cannot read any more.
    [Fact]
    public async Task RefusesAnEventItsStateHasNoRuleForAndWritesNothing()
    {
        var subject = UniqueNames.Subject("book");
        var decider = Decider.For(_bookState, (AcquireBook _, Book _) => [new BookAcquired("2001 - A Space Odyssey"), new BookShelved("A1")]);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).ExecuteAsync(decider, Acquire(subject), TestContext.Current.CancellationToken));

        Assert.Equal(
            $"Refusing to write an event of the type '{BookShelved.EventType}' to the subject '{subject}', since the state of the decider has no rule for it and could not read the subject any more.",
            exception.Message);
        Assert.Empty(await ReadIdsAsync(subject));
    }

    // A type that names another event as itself, without deriving from it, would otherwise be
    // written under the event type of the event it names, which the state has a rule for.
    [Fact]
    public async Task RefusesAnEventThatNamesAnotherEventAsItselfAndWritesNothing()
    {
        var subject = UniqueNames.Subject("book");
        var decider = Decider.For(_bookState, (AcquireBook _, Book _) => [new ForeignTyped("2001 - A Space Odyssey")]);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).ExecuteAsync(decider, Acquire(subject), TestContext.Current.CancellationToken));

        Assert.Equal(
            "The type 'ArchitectureKit.Tests.ExecuteTests.ForeignTyped' declares no event type, since it does not implement IEvent<ArchitectureKit.Tests.ExecuteTests.ForeignTyped>.",
            exception.Message);
        Assert.Empty(await ReadIdsAsync(subject));
    }

    // A class that derives from an event and names itself declares an event type of its own, so it
    // is written and read with that one rather than with the one of its base class, which the state
    // has a rule for as well. Since such a class implements IEvent<TSelf> for both, it also keeps
    // IEvent<TSelf> from implementing a member of IEvent by default later, which such a class would
    // inherit twice, so that it would no longer compile (CS8705).
    [Fact]
    public async Task WritesAndReadsADerivedEventThatNamesItselfWithItsOwnEventType()
    {
        var subject = UniqueNames.Subject("book");
        var store = new Store(database.Client, Source);
        var state = new State<string>("")
            .Evolve<BookAdded>((_, added) => added.Title)
            .Evolve<RareBookAdded>((_, added) => $"{added.Title}, {added.Edition}");
        var decider = Decider.For(state, (AcquireBook command, string _) => [new RareBookAdded(command.Title, "first edition")]);

        var written = await store.ExecuteAsync(decider, Acquire(subject, "Dune"), TestContext.Current.CancellationToken);

        Assert.Equal(RareBookAdded.EventType, Assert.Single(written).Type);
        Assert.Equal("Dune, first edition", await store.LoadAsync(state, subject, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    public async Task RefusesAnEventThatIsNullAndWritesNothing(int index, int count)
    {
        var subject = UniqueNames.Subject("book");
        var events = Enumerable.Range(0, count).Select(position => position == index ? null! : (IEvent)new BookAcquired($"Volume {position}")).ToArray();
        var decider = Decider.For(_bookState, (AcquireBook _, Book _) => events);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).ExecuteAsync(decider, Acquire(subject), TestContext.Current.CancellationToken));

        Assert.Equal($"Refusing to write to the subject '{subject}', since the event at index {index} that the decider returned is null.", exception.Message);
        Assert.Empty(await ReadIdsAsync(subject));
    }

    [Fact]
    public async Task ChecksForEventsThatAreNullBeforeTheRulesAndTheEncoding()
    {
        var subject = UniqueNames.Subject("book");
        var decider = Decider.For(_bookState, (AcquireBook _, Book _) => [new BookShelved("A1"), new BookMeasured(double.NaN), null!]);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).ExecuteAsync(decider, Acquire(subject), TestContext.Current.CancellationToken));

        Assert.Contains("is null", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChecksTheRulesBeforeTheEncoding()
    {
        var subject = UniqueNames.Subject("book");
        var state = new State<Book>(new Book(null, null)).Ignore<BookMeasured>();
        var decider = Decider.For(state, (AcquireBook _, Book _) => [new BookMeasured(double.NaN), new BookShelved("A1")]);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).ExecuteAsync(decider, Acquire(subject), TestContext.Current.CancellationToken));

        Assert.Contains("has no rule", exception.Message, StringComparison.Ordinal);
    }

    public static TheoryData<IEvent> EventsThatCannotBeEncoded => new()
    {
        new BookMeasured(double.NaN),
        new BookMeasured(double.PositiveInfinity),
        new BookNoted(Cycle()),
    };

    [Theory]
    [MemberData(nameof(EventsThatCannotBeEncoded))]
    public async Task RefusesDataThatCannotBeEncodedAsPermanentAndWritesNothing(IEvent @event)
    {
        var subject = UniqueNames.Subject("book");
        var state = new State<Book>(new Book(null, null)).Ignore<BookAcquired>().Ignore<BookMeasured>().Ignore<BookNoted>();
        var decider = Decider.For(state, (AcquireBook _, Book _) => [new BookAcquired("2001 - A Space Odyssey"), @event]);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).ExecuteAsync(decider, Acquire(subject), TestContext.Current.CancellationToken));

        Assert.Equal($"Refusing to write an event of the type '{EventTypes.Of(@event)}' to the subject '{subject}', since its data cannot be written as JSON.", exception.Message);
        Assert.NotNull(exception.InnerException);
        Assert.Empty(await ReadIdsAsync(subject));
    }

    [Fact]
    public async Task RefusesAnEventWhoseConverterFailsAsPermanentKeepsTheFailureAndWritesNothing()
    {
        var subject = UniqueNames.Subject("book");
        var state = new State<Book>(new Book(null, null)).Ignore<BookAcquired>().Ignore<BookAppraised>();
        var decider = Decider.For(state, (AcquireBook _, Book _) => [new BookAcquired("2001 - A Space Odyssey"), new BookAppraised(new Unwritable())]);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).ExecuteAsync(decider, Acquire(subject), TestContext.Current.CancellationToken));

        Assert.Equal($"Refusing to write an event of the type '{BookAppraised.EventType}' to the subject '{subject}', since its data cannot be written as JSON.", exception.Message);
        var failure = Assert.IsType<InvalidOperationException>(exception.InnerException);
        Assert.Equal(UnwritableConverter.Refusal, failure.Message);
        Assert.Empty(await ReadIdsAsync(subject));
    }

    // Trying again would fail the same way, so a cancellation does not hide the mistake.
    [Fact]
    public async Task RefusesDataThatCannotBeEncodedAlsoIfCanceledWhileDeciding()
    {
        using var cancellation = new CancellationTokenSource();
        var state = new State<Book>(new Book(null, null)).Ignore<BookMeasured>();
        var decider = Decider.For(state, async (AcquireBook _, Book _, CancellationToken _) =>
        {
            await cancellation.CancelAsync();
            return (IReadOnlyList<IEvent>)[new BookMeasured(double.NaN)];
        });

        await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).ExecuteAsync(decider, Acquire(UniqueNames.Subject("book")), cancellation.Token));
    }

    [Fact]
    public async Task StoresTheDataAsTheKitWritesIt()
    {
        var subject = UniqueNames.Subject("book");
        var written = await new Store(database.Client, Source).ExecuteAsync(_acquireBook, Acquire(subject, "<2001> & \"A Space Odyssey\""), TestContext.Current.CancellationToken);

        var stored = await database.Client.ReadEventsAsync(subject, new ReadEventsOptions(Recursive: false), TestContext.Current.CancellationToken).SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(written[0].Id, stored.Id);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(new BookAcquired("<2001> & \"A Space Odyssey\""), JsonFormat.Options), stored.Data));
    }

    [Fact]
    public async Task WritesAnEventItsStateIgnores()
    {
        var subject = UniqueNames.Subject("book");
        var decider = Decider.For(_bookState, (AcquireBook _, Book _) => [new BookRemarked("A classic.")]);

        await new Store(database.Client, Source).ExecuteAsync(decider, Acquire(subject), TestContext.Current.CancellationToken);

        Assert.Single(await ReadIdsAsync(subject));
    }

    [Fact]
    public async Task ReportsAnUnreachableDatabase()
    {
        var exception = await Assert.ThrowsAsync<TransientException>(() => new Store(new UnreachableDatabase().CreateClient(), Source).ExecuteAsync(_acquireBook, Acquire("/books/42"), TestContext.Current.CancellationToken));

        Assert.Equal("Reading the subject '/books/42' failed.", exception.Message);
    }

    [Fact]
    public async Task ReportsATechnicalFailureOfTheWriteAsPermanent()
    {
        var store = new Store(database.Client, "not a source");

        var exception = await Assert.ThrowsAsync<PermanentException>(() => store.ExecuteAsync(_acquireBook, Acquire(UniqueNames.Subject("book")), TestContext.Current.CancellationToken));

        Assert.IsType<DbApiException>(exception.InnerException);
    }

    [Fact]
    public async Task FailsWhenStoredDataDoesNotMatchTheRule()
    {
        var subject = UniqueNames.Subject("book");
        await database.Client.WriteEventsAsync(
            [new EventCandidate(Source, subject, BookBorrowed.EventType, JsonSerializer.SerializeToElement(new { reader = 42 }))],
            token: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).ExecuteAsync(_borrowBook, Borrow(subject, "jane"), TestContext.Current.CancellationToken));

        Assert.Equal($"The data of an event of the type '{BookBorrowed.EventType}' cannot be read.", exception.Message);
    }

    [Fact]
    public async Task ReportsASchemaViolationAsPermanent()
    {
        await database.Client.RegisterEventSchemaAsync(
            BookCatalogued.EventType,
            JsonDocument.Parse("""{"type":"object","properties":{"number":{"type":"integer"}},"required":["number"]}""").RootElement,
            TestContext.Current.CancellationToken);
        var state = new State<Book>(new Book(null, null)).Ignore<BookCatalogued>();
        var decider = Decider.For(state, (AcquireBook _, Book _) => [new BookCatalogued("not a number")]);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).ExecuteAsync(decider, Acquire(UniqueNames.Subject("book")), TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.EventSchemaViolated, Assert.IsType<DbApiException>(exception.InnerException).Code);
    }

    [Fact]
    public async Task ReportsAFailingUpcaster()
    {
        var subject = UniqueNames.Subject("book");
        await database.Client.WriteEventsAsync(
            [new EventCandidate(Source, subject, "io.architecturekit.test.execute.book-lent", JsonSerializer.SerializeToElement(new { borrower = "jane" }))],
            token: TestContext.Current.CancellationToken);
        var state = new State<Book>(new Book(null, null))
            .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader })
            .UpcastWith(new Upcasters().Upcast("io.architecturekit.test.execute.book-lent", _ => throw new InvalidOperationException("The upcaster is broken.")));
        var decider = Decider.For(state, (BorrowBook command, Book _) => [new BookBorrowed(command.Reader)]);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).ExecuteAsync(decider, Borrow(subject, "john"), TestContext.Current.CancellationToken));

        Assert.Equal("Upcasting the event type 'io.architecturekit.test.execute.book-lent' failed.", exception.Message);
    }

    // The caller decides what to do about a conflict, unless the store is told to decide again.
    [Fact]
    public async Task ReportsAConflictRatherThanDecidingAgain()
    {
        var subject = UniqueNames.Subject("book");
        var decisions = 0;
        var decider = Decider.For(_bookState, async (BorrowBook command, Book _, CancellationToken _) =>
        {
            Interlocked.Increment(ref decisions);
            await WriteAsync(subject, new BookRemarked("Someone else was faster."));
            return (IReadOnlyList<IEvent>)[new BookBorrowed(command.Reader)];
        });

        await Assert.ThrowsAsync<ConflictException>(() => new Store(database.Client, Source).ExecuteAsync(decider, Borrow(subject, "jane"), TestContext.Current.CancellationToken));

        Assert.Equal(1, decisions);
    }

    public static TheoryData<string, IReadOnlyList<Precondition>?> PreconditionsThatCannotBeHonored => new()
    {
        { "none", [] },
        { "null", null },
        { "Unconditionally among others", [Precondition.Unconditionally(), Precondition.OnStateRead()] },
        { "a precondition that is null", [Precondition.OnStateRead(), null!] },
    };

    // A dead database shows that nothing is read before the preconditions are refused, with the same
    // exception that Precondition.Check throws.
    [Theory]
    [MemberData(nameof(PreconditionsThatCannotBeHonored))]
    public async Task RefusesPreconditionsThatCannotBeHonoredBeforeReading(string name, IReadOnlyList<Precondition>? preconditions)
    {
        _ = name;
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.ServiceUnavailable, "unavailable"));
        var command = new AcquireBook("/books/42", "2001 - A Space Odyssey", preconditions!);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(fakeDatabase.CreateClient(), Source).ExecuteAsync(_acquireBook, command, TestContext.Current.CancellationToken));

        Assert.Equal(Assert.Throws<PermanentException>(() => Precondition.Check(command)).Message, exception.Message);
        Assert.Empty(fakeDatabase.Requests);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("9223372036854775808")]
    public async Task RefusesAnEventIdThatIsNotARevisionBeforeReading(string eventId)
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.ServiceUnavailable, "unavailable"));

        var exception = await Assert.ThrowsAsync<NotARevisionException>(() =>
            new Store(fakeDatabase.CreateClient(), Source).ExecuteAsync(_acquireBook, Acquire("/books/42", "2001", Precondition.OnEventId("/books/42", eventId)), TestContext.Current.CancellationToken));

        Assert.Equal(eventId, exception.Revision);
        Assert.Empty(fakeDatabase.Requests);
    }

    [Fact]
    public async Task RefusesACommandWhoseSubjectIsNullBeforeReading()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.ServiceUnavailable, "unavailable"));

        var exception = await Assert.ThrowsAsync<PermanentException>(() =>
            new Store(fakeDatabase.CreateClient(), Source).ExecuteAsync(_acquireBook, Acquire(null!), TestContext.Current.CancellationToken));

        Assert.Equal("The command 'ArchitectureKit.Tests.ExecuteTests.AcquireBook' has a subject that is null.", exception.Message);
        Assert.Empty(fakeDatabase.Requests);
    }

    [Fact]
    public async Task WritesNothingWithATokenThatIsCanceled()
    {
        var subject = UniqueNames.Subject("book");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new Store(database.Client, Source).ExecuteAsync(_acquireBook, Acquire(subject), cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Empty(await ReadIdsAsync(subject));
    }

    [Fact]
    public async Task WritesNothingIfCanceledHalfwayThroughReading()
    {
        var subject = UniqueNames.Subject("book");
        await WriteAsync(subject, new BookAcquired("2001 - A Space Odyssey"), new BookBorrowed("jane"));
        using var cancellation = new CancellationTokenSource();
        var state = new State<Book>(new Book(null, null))
            .Evolve<BookAcquired>((book, acquired) =>
            {
                cancellation.Cancel();
                return book with { Title = acquired.Title };
            })
            .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader });
        var decider = Decider.For(state, (AcquireBook command, Book _) => [new BookAcquired(command.Title)]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new Store(database.Client, Source).ExecuteAsync(decider, Acquire(subject), cancellation.Token));

        Assert.Equal(2, (await ReadIdsAsync(subject)).Count);
    }

    // Once the write has begun, the token no longer stops it, so a token that is canceled while
    // deciding must not lead to a write.
    [Fact]
    public async Task WritesNothingIfCanceledWhileDeciding()
    {
        var subject = UniqueNames.Subject("book");
        using var cancellation = new CancellationTokenSource();
        var decider = Decider.For(_bookState, async (AcquireBook command, Book _, CancellationToken _) =>
        {
            await cancellation.CancelAsync();
            return (IReadOnlyList<IEvent>)[new BookAcquired(command.Title)];
        });

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new Store(database.Client, Source).ExecuteAsync(decider, Acquire(subject), cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal($"Writing to the subject '{subject}' was canceled.", exception.Message);
        Assert.Empty(await ReadIdsAsync(subject));
    }

    private static AcquireBook Acquire(string subject, string title = "2001 - A Space Odyssey", params Precondition[] preconditions) =>
        new(subject, title, preconditions.Length == 0 ? [Precondition.Unconditionally()] : preconditions);

    private static BorrowBook Borrow(string subject, string reader, params Precondition[] preconditions) =>
        new(subject, reader, preconditions.Length == 0 ? [Precondition.OnStateRead()] : preconditions);

    // Decides as _borrowBook does, on a state that starts from the latest acquisition.
    private static Decider<BorrowBook, Book> BorrowBookFromTheLatestAcquisition()
    {
        var state = new State<Book>(new Book(null, null))
            .Evolve<BookAcquired>((book, acquired) => book with { Title = acquired.Title })
            .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader })
            .FromLatest<BookAcquired>();

        return Decider.For(state, (BorrowBook command, Book book, CancellationToken cancellationToken) => _borrowBook.DecideAsync(command, book, cancellationToken));
    }

    private static Node Cycle()
    {
        var node = new Node();
        node.Next = node;

        return node;
    }

    private async Task<IReadOnlyList<string>> ReadIdsAsync(string subject)
    {
        return await database.Client
            .ReadEventsAsync(subject, new ReadEventsOptions(Recursive: false), TestContext.Current.CancellationToken)
            .Select(@event => @event.Id)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    private async Task WriteAsync(string subject, params IEvent[] events)
    {
        await database.Client.WriteEventsAsync(
            events.Select(@event => new EventCandidate(Source, subject, EventTypes.Of(@event), JsonSerializer.SerializeToElement(@event, @event.GetType(), JsonFormat.Options))),
            token: CancellationToken.None);
    }

    public sealed record Book(string? Title, string? Reader);

    public sealed record AcquireBook(string Subject, string Title, IReadOnlyList<Precondition> Preconditions) : ICommand;

    public sealed record BorrowBook(string Subject, string Reader, IReadOnlyList<Precondition> Preconditions) : ICommand;

    public sealed record BookAcquired(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.execute.book-acquired";
    }

    public sealed record BookBorrowed(string Reader) : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.execute.book-borrowed";
    }

    public sealed record BookRemarked(string Remark) : IEvent<BookRemarked>
    {
        public static string EventType => "io.architecturekit.test.execute.book-remarked";
    }

    public sealed record BookShelved(string Shelf) : IEvent<BookShelved>
    {
        public static string EventType => "io.architecturekit.test.execute.book-shelved";
    }

    // Names BookAcquired as itself, without deriving from it, and has the same shape, so that only
    // its type tells it apart.
    public sealed record ForeignTyped(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.execute.foreign-typed";
    }

    public record BookAdded(string Title) : IEvent<BookAdded>
    {
        public static string EventType => "io.architecturekit.test.execute.book-added";
    }

    public sealed record RareBookAdded(string Title, string Edition) : BookAdded(Title), IEvent<RareBookAdded>
    {
        public static new string EventType => "io.architecturekit.test.execute.rare-book-added";
    }

    public sealed record BookMeasured(double Height) : IEvent<BookMeasured>
    {
        public static string EventType => "io.architecturekit.test.execute.book-measured";
    }

    public sealed record BookNoted(object Note) : IEvent<BookNoted>
    {
        public static string EventType => "io.architecturekit.test.execute.book-noted";
    }

    public sealed record BookCatalogued(string Number) : IEvent<BookCatalogued>
    {
        public static string EventType => "io.architecturekit.test.execute.book-catalogued";
    }

    internal sealed record BookAppraised(Unwritable Value) : IEvent<BookAppraised>
    {
        public static string EventType => "io.architecturekit.test.execute.book-appraised";
    }

    public sealed class Node
    {
        public Node? Next { get; set; }
    }
}
