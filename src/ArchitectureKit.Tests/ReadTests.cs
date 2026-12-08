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

namespace ArchitectureKit.Tests;

public class ReadTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private const string Largest = "9223372036854775807";

    [Fact]
    public async Task ReadsTheEventsOfASubjectInOrder()
    {
        var subject = UniqueNames.Subject("read");
        var written = await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"), new BookReturned());

        var events = await ReadAllAsync(Store(), Subjects.Exact(subject));

        Assert.Equal(Ids(written), Ids(events));
        Assert.Equal([BookAcquired.EventType, BookBorrowed.EventType, BookReturned.EventType], events.Select(@event => @event.Type));
    }

    [Fact]
    public async Task ReadsAnExactSubjectWithoutTheSubjectsBelowIt()
    {
        var subject = UniqueNames.Subject("read");
        var written = await WriteAsync(subject, new BookAcquired("2010"));
        await WriteAsync($"{subject}/copies/1", new BookBorrowed("jane"));

        var events = await ReadAllAsync(Store(), Subjects.Exact(subject));

        Assert.Equal(Ids(written), Ids(events));
    }

    // A subject that only starts like the subject of the tree, without a slash after it, is no
    // subject below it.
    [Fact]
    public async Task ReadsASubjectTreeWithTheSubjectsBelowIt()
    {
        var subject = UniqueNames.Subject("read");
        var first = await WriteAsync(subject, new BookAcquired("2061"));
        var second = await WriteAsync($"{subject}/copies/1", new BookBorrowed("jane"));
        await WriteAsync($"{subject}-other", new BookAcquired("3001"));

        var events = await ReadAllAsync(Store(), Subjects.Tree(subject));

        Assert.Equal(Ids(first).Concat(Ids(second)), Ids(events));
    }

    [Fact]
    public async Task ReadsEveryEventWithoutOptions()
    {
        var subject = UniqueNames.Subject("read");
        var written = await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"));

        var events = await ReadAllAsync(Store(), Subjects.Exact(subject), options: null);

        Assert.Equal(Ids(written), Ids(events));
    }

    [Fact]
    public async Task StopsWhenTheCallerStops()
    {
        var subject = UniqueNames.Subject("read");
        var written = await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"), new BookReturned());

        var events = new List<Event>();
        await foreach (var @event in Store().ReadAsync(Subjects.Exact(subject), cancellationToken: TestContext.Current.CancellationToken))
        {
            events.Add(@event);
            break;
        }

        Assert.Equal(Ids(written).Take(1), Ids(events));
    }

    // Every enumeration reads anew, so that a read can be handed around and enumerated later, and
    // always hands out what is stored then.
    [Fact]
    public async Task ReadsAnewOnEveryEnumeration()
    {
        var subject = UniqueNames.Subject("read");
        var first = await WriteAsync(subject, new BookAcquired("2001"));
        var read = Store().ReadAsync(Subjects.Exact(subject), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Ids(first), Ids(await ToListAsync(read)));

        var second = await WriteAsync(subject, new BookBorrowed("jane"));

        Assert.Equal(Ids(first).Concat(Ids(second)), Ids(await ToListAsync(read)));
    }

    [Fact]
    public async Task FromEventIncludesTheEventWithTheGivenId()
    {
        var (subject, ids) = await WriteBooksAsync();

        Assert.Equal(ids[1..], await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.FromEvent(ids[1]) }));
    }

    [Fact]
    public async Task AfterEventLeavesOutTheEventWithTheGivenId()
    {
        var (subject, ids) = await WriteBooksAsync();

        Assert.Equal(ids[2..], await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.AfterEvent(ids[1]) }));
    }

    [Fact]
    public async Task UpToEventIncludesTheEventWithTheGivenId()
    {
        var (subject, ids) = await WriteBooksAsync();

        Assert.Equal(ids[..3], await ReadIdsAsync(subject, new ReadOptions { UpperBound = UpperBound.UpToEvent(ids[2]) }));
    }

    [Fact]
    public async Task BeforeEventLeavesOutTheEventWithTheGivenId()
    {
        var (subject, ids) = await WriteBooksAsync();

        Assert.Equal(ids[..2], await ReadIdsAsync(subject, new ReadOptions { UpperBound = UpperBound.BeforeEvent(ids[2]) }));
    }

    [Fact]
    public async Task ReadsWhatLiesBetweenALowerAndAnUpperBound()
    {
        var (subject, ids) = await WriteBooksAsync();

        Assert.Equal(ids[1..4], await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.FromEvent(ids[1]), UpperBound = UpperBound.UpToEvent(ids[3]) }));
        Assert.Equal(ids[1..3], await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.FromEvent(ids[1]), UpperBound = UpperBound.BeforeEvent(ids[3]) }));
        Assert.Equal(ids[2..4], await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.AfterEvent(ids[1]), UpperBound = UpperBound.UpToEvent(ids[3]) }));
        Assert.Equal(ids[2..3], await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.AfterEvent(ids[1]), UpperBound = UpperBound.BeforeEvent(ids[3]) }));
        Assert.Equal(ids[2..3], await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.FromEvent(ids[2]), UpperBound = UpperBound.UpToEvent(ids[2]) }));
    }

    // IDs ascend across all subjects, so an event of another subject marks a place as well.
    [Fact]
    public async Task TakesABoundThatIsNotAnEventOfTheSubjectsThatAreRead()
    {
        var subject = UniqueNames.Subject("read");
        var before = await WriteAsync(subject, new BookAcquired("2001"));
        var elsewhere = await WriteAsync(UniqueNames.Subject("elsewhere"), new BookAcquired("2010"));
        var after = await WriteAsync(subject, new BookBorrowed("jane"));

        Assert.Equal(Ids(after), await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.AfterEvent(elsewhere[0].Id) }));
        Assert.Equal(Ids(before), await ReadIdsAsync(subject, new ReadOptions { UpperBound = UpperBound.BeforeEvent(elsewhere[0].Id) }));
    }

    [Fact]
    public async Task TakesTheLargestRevisionForAnId()
    {
        var (subject, ids) = await WriteBooksAsync();

        Assert.Equal(ids, await ReadIdsAsync(subject, new ReadOptions { UpperBound = UpperBound.UpToEvent(Largest) }));
        Assert.Empty(await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.FromEvent(Largest) }));
    }

    // A range after the last event is empty only for now, since events can still come there, so it
    // is no empty range, and a read of it hands out the events that are written into it later.
    [Fact]
    public async Task HandsOutNoEventForARangeThatIsEmptyOnlyForNowButTheEventsThatComeThereLater()
    {
        var (subject, ids) = await WriteBooksAsync();
        var afterTheLast = new ReadOptions { LowerBound = LowerBound.AfterEvent(ids[^1]) };

        Assert.Empty(await ReadIdsAsync(subject, afterTheLast));

        var later = await WriteAsync(subject, new BookAcquired("2061"));

        Assert.Equal(Ids(later), await ReadIdsAsync(subject, afterTheLast));
    }

    [Fact]
    public async Task HandsOutTheNewestEventFirstWithinTheBounds()
    {
        var (subject, ids) = await WriteBooksAsync();

        Assert.Equal(ids.Reverse(), await ReadIdsAsync(subject, new ReadOptions { Order = ReadOrder.NewestFirst }));
        Assert.Equal(
            ids[1..3].Reverse(),
            await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.FromEvent(ids[1]), UpperBound = UpperBound.BeforeEvent(ids[3]), Order = ReadOrder.NewestFirst }));
    }

    [Fact]
    public async Task ReadsASubjectTreeNewestFirst()
    {
        var subject = UniqueNames.Subject("read");
        var first = await WriteAsync(subject, new BookAcquired("2001"));
        var second = await WriteAsync($"{subject}/copies/1", new BookBorrowed("jane"));

        var events = await ReadAllAsync(Store(), Subjects.Tree(subject), new ReadOptions { Order = ReadOrder.NewestFirst });

        Assert.Equal(Ids(second).Concat(Ids(first)), Ids(events));
    }

    [Theory]
    [InlineData(IfLatestEventIsMissing.ReadEverything)]
    [InlineData(IfLatestEventIsMissing.ReadNothing)]
    public async Task ReadsFromTheLatestEventOfTheTypeIncludingIt(IfLatestEventIsMissing ifMissing)
    {
        var subject = UniqueNames.Subject("read");
        var written = await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"), new BookAcquired("2010"), new BookBorrowed("john"));

        var ids = await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.FromLatestEvent(subject, BookAcquired.EventType, ifMissing) });

        Assert.Equal(Ids(written)[2..], ids);
    }

    [Fact]
    public async Task ReadsEverythingOrNothingIfTheLatestEventIsMissing()
    {
        var subject = UniqueNames.Subject("read");
        var written = await WriteAsync(subject, new BookBorrowed("jane"), new BookReturned());

        Assert.Equal(Ids(written), await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.FromLatestEvent(subject, BookAcquired.EventType, IfLatestEventIsMissing.ReadEverything) }));
        Assert.Empty(await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.FromLatestEvent(subject, BookAcquired.EventType, IfLatestEventIsMissing.ReadNothing) }));
    }

    // A value that was never set is the default of the enum, and reading everything is the harmless
    // outcome for it, since it may read more than needed, but leaves no event out.
    [Fact]
    public async Task ReadsEverythingIfTheLatestEventIsMissingForTheDefault()
    {
        var subject = UniqueNames.Subject("read");
        var written = await WriteAsync(subject, new BookBorrowed("jane"), new BookReturned());

        Assert.Equal(IfLatestEventIsMissing.ReadEverything, default);
        Assert.Equal(Ids(written), await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.FromLatestEvent(subject, BookAcquired.EventType, default) }));
    }

    [Fact]
    public async Task LooksForTheLatestEventOnTheGivenSubjectAloneNotBelowIt()
    {
        var subject = UniqueNames.Subject("read");
        var written = await WriteAsync(subject, new BookBorrowed("jane"));
        await WriteAsync($"{subject}/copies/1", new BookAcquired("2001"));

        var ids = await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.FromLatestEvent(subject, BookAcquired.EventType, IfLatestEventIsMissing.ReadNothing) });

        Assert.Empty(ids);
        Assert.Equal(
            Ids(written),
            await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.FromLatestEvent(subject, BookAcquired.EventType, IfLatestEventIsMissing.ReadEverything) }));
    }

    [Fact]
    public async Task ReadsASubjectTreeFromTheLatestEventOfASubjectInIt()
    {
        var subject = UniqueNames.Subject("read");
        var copy = $"{subject}/copies/1";
        await WriteAsync(subject, new BookAcquired("2001"));
        var reset = await WriteAsync(copy, new BookAcquired("2010"));
        var after = await WriteAsync(subject, new BookBorrowed("jane"));

        var events = await ReadAllAsync(
            Store(),
            Subjects.Tree(subject),
            new ReadOptions { LowerBound = LowerBound.FromLatestEvent(copy, BookAcquired.EventType, IfLatestEventIsMissing.ReadNothing) });

        Assert.Equal(Ids(reset).Concat(Ids(after)), Ids(events));
    }

    [Fact]
    public async Task ReadsFromTheLatestEventUpToAnUpperBound()
    {
        var subject = UniqueNames.Subject("read");
        var ids = Ids(await WriteAsync(subject, new BookBorrowed("jane"), new BookAcquired("2001"), new BookReturned(), new BookBorrowed("john")));

        Assert.Equal(
            ids[1..3],
            await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.FromLatestEvent(subject, BookAcquired.EventType, IfLatestEventIsMissing.ReadNothing), UpperBound = UpperBound.UpToEvent(ids[2]) }));
        Assert.Equal(
            ids[..3],
            await ReadIdsAsync(subject, new ReadOptions { LowerBound = LowerBound.FromLatestEvent(subject, "io.architecturekit.test.read.missing", IfLatestEventIsMissing.ReadEverything), UpperBound = UpperBound.UpToEvent(ids[2]) }));
    }

    // The database cannot read from an event that lies after where the read ends, and refuses it,
    // which no retry changes.
    [Fact]
    public async Task IsRefusedPermanentlyIfTheLatestEventComesAfterTheUpperBound()
    {
        var subject = UniqueNames.Subject("read");
        var ids = Ids(await WriteAsync(subject, new BookBorrowed("jane"), new BookAcquired("2001")));
        var fromLatest = LowerBound.FromLatestEvent(subject, BookAcquired.EventType, IfLatestEventIsMissing.ReadNothing);

        foreach (var upperBound in new[] { UpperBound.UpToEvent(ids[0]), UpperBound.BeforeEvent(ids[1]) })
        {
            var exception = await Assert.ThrowsAsync<PermanentException>(() => ReadIdsAsync(subject, new ReadOptions { LowerBound = fromLatest, UpperBound = upperBound }));

            Assert.Equal($"Reading the subject '{subject}' failed.", exception.Message);
            Assert.Equal(ErrorCodes.RangeUnsatisfiable, Assert.IsType<DbApiException>(exception.InnerException).Code);
        }
    }

    // Whatever a read can tell without the database is refused when it is called, before anything
    // is read, with exactly what Check refuses it with. The database of the store cannot be
    // reached, so a read that asked it would fail differently.
    [Fact]
    public void RefusesWhatCheckRefusesWhenItIsCalled()
    {
        var store = new Store(new UnreachableDatabase().CreateClient(), Source);
        var refused = new[]
        {
            new ReadOptions { LowerBound = LowerBound.FromEvent("abc") },
            new ReadOptions { UpperBound = UpperBound.BeforeEvent("0") },
            new ReadOptions { LowerBound = LowerBound.AfterEvent("5"), UpperBound = UpperBound.BeforeEvent("abc") },
            new ReadOptions { LowerBound = LowerBound.FromLatestEvent("/books", BookAcquired.EventType, IfLatestEventIsMissing.ReadNothing), Order = ReadOrder.NewestFirst },
        };

        foreach (var options in refused)
        {
            var expected = Record.Exception(options.Check);
            var exception = Record.Exception(() => store.ReadAsync(Subjects.Exact("/books"), options, TestContext.Current.CancellationToken));

            Assert.NotNull(expected);
            Assert.IsType(expected.GetType(), exception);
            Assert.Equal(expected.Message, exception.Message);
        }
    }

    // Without the check of the kit, the database refuses bounds that leave no room for an event, so
    // the kit has to refuse the same bounds, and no others. The database is handed the bounds
    // directly rather than through the kit, so that the kit is compared with the database, not
    // with itself. The subject holds no event of the type to read from the latest event of, so
    // that the database reads everything for it.
    [Fact]
    public async Task RefusesExactlyTheBoundsTheDatabaseRefuses()
    {
        var (subject, _) = await WriteBooksAsync();
        const string MissingType = "io.architecturekit.test.read.shelf-reset";

        var lowerBounds = new List<(LowerBound? Kit, Bound? Database, ReadFromLatestEvent? FromLatestEvent)>
        {
            (null, null, null),
            (
                LowerBound.FromLatestEvent(subject, MissingType, IfLatestEventIsMissing.ReadEverything),
                null,
                new ReadFromLatestEvent(subject, MissingType, ReadIfEventIsMissing.ReadEverything)
            ),
        };
        var upperBounds = new List<(UpperBound? Kit, Bound? Database)> { (null, null) };
        foreach (var id in new[] { "0", "1", "2", "3" })
        {
            lowerBounds.Add((LowerBound.FromEvent(id), new Bound(id, BoundType.Inclusive), null));
            lowerBounds.Add((LowerBound.AfterEvent(id), new Bound(id, BoundType.Exclusive), null));
            upperBounds.Add((UpperBound.UpToEvent(id), new Bound(id, BoundType.Inclusive)));
            upperBounds.Add((UpperBound.BeforeEvent(id), new Bound(id, BoundType.Exclusive)));
        }

        foreach (var lower in lowerBounds)
        {
            foreach (var upper in upperBounds)
            {
                var databaseOptions = new ReadEventsOptions(Recursive: false, LowerBound: lower.Database, UpperBound: upper.Database, FromLatestEvent: lower.FromLatestEvent);
                var options = new ReadOptions { LowerBound = lower.Kit, UpperBound = upper.Kit };
                var bounds = $"{(object?)lower.Kit ?? "no lower bound"} and {(object?)upper.Kit ?? "no upper bound"}";

                var databaseRefusal = await Record.ExceptionAsync(async () =>
                {
                    await foreach (var _ in database.Client.ReadEventsAsync(subject, databaseOptions, TestContext.Current.CancellationToken))
                    {
                    }
                });
                var refusal = Record.Exception(() => Store().ReadAsync(Subjects.Exact(subject), options, TestContext.Current.CancellationToken));
                var isRefusedByTheDatabase = databaseRefusal is not null;
                var isRefused = refusal is not null;

                Assert.True(refusal is null or EmptyRangeException, $"The kit refuses {bounds} with {refusal}.");
                Assert.True(isRefused == isRefusedByTheDatabase, $"The kit and the database disagree on {bounds}: the database refuses them with {databaseRefusal}, the kit with {refusal}.");
                if (!isRefused)
                {
                    await ReadAllAsync(Store(), Subjects.Exact(subject), options);
                }
            }
        }
    }

    [Fact]
    public async Task RefusesAnEventWhoseHashDoesNotMatchWithoutHandingItOut()
    {
        var events = FakeDatabase.HashedEvents("/books/42", (BookAcquired.EventType, """{"title":"2001"}"""), (BookBorrowed.EventType, """{"reader":"jane"}"""));
        var tampered = events[1].Replace("\"reader\":\"jane\"", "\"reader\":\"john\"", StringComparison.Ordinal);
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events([events[0], tampered]));
        var handedOut = new List<Event>();

        var exception = await Assert.ThrowsAsync<UnverifiedException>(async () =>
        {
            await foreach (var @event in new Store(fakeDatabase.CreateClient(), Source).ReadAsync(Subjects.Exact("/books/42"), cancellationToken: TestContext.Current.CancellationToken))
            {
                handedOut.Add(@event);
            }
        });

        Assert.Equal("The event '1' on the subject '/books/42' could not be verified.", exception.Message);
        Assert.Equal(["0"], handedOut.Select(@event => @event.Id));
    }

    [Fact]
    public async Task HandsOutEventsWhoseHashesMatch()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events(FakeDatabase.HashedEvents(
            "/books/42",
            (BookAcquired.EventType, """{"title":"2001"}"""),
            (BookBorrowed.EventType, """{"reader":"jane"}"""))));

        var events = await ReadAllAsync(new Store(fakeDatabase.CreateClient(), Source), Subjects.Exact("/books/42"));

        Assert.Equal(["0", "1"], events.Select(@event => @event.Id));
    }

    // The database of the tests signs its events, so a store with the key of another database
    // refuses them, which shows that a read checks signatures as well.
    [Fact]
    public async Task ChecksSignaturesIfTheStoreHasAKey()
    {
        var subject = UniqueNames.Subject("read");
        var written = await WriteAsync(subject, new BookAcquired("2001"));

        var events = await ReadAllAsync(Store(new StoreOptions { SignatureVerificationKey = database.VerificationKey }), Subjects.Exact(subject));
        await Assert.ThrowsAsync<UnverifiedException>(() =>
            ReadAllAsync(Store(new StoreOptions { SignatureVerificationKey = TestKeys.AnotherVerificationKey }), Subjects.Exact(subject)));

        Assert.Equal(Ids(written), Ids(events));
    }

    [Fact]
    public async Task SortsARejectedApiTokenAsPermanentNamingTheSubjects()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.Unauthorized, "Unauthorized"));
        var store = new Store(fakeDatabase.CreateClient(), Source);

        var exact = await Assert.ThrowsAsync<PermanentException>(() => ReadAllAsync(store, Subjects.Exact("/books")));
        var tree = await Assert.ThrowsAsync<PermanentException>(() => ReadAllAsync(store, Subjects.Tree("/books")));

        Assert.Equal("Reading the subject '/books' failed, since the database rejected the API token.", exact.Message);
        Assert.Equal("Reading the subject '/books' and the subjects below it failed, since the database rejected the API token.", tree.Message);
    }

    [Fact]
    public async Task SortsAnUnreachableDatabaseAsTransient()
    {
        var exception = await Assert.ThrowsAsync<TransientException>(() => ReadAllAsync(new Store(new UnreachableDatabase().CreateClient(), Source), Subjects.Exact("/books")));

        Assert.Equal("Reading the subject '/books' failed.", exception.Message);
    }

    // A read that is canceled has handed out only some of the events, so it fails rather than
    // ending as if it were complete, also if it is canceled after the last event.
    [Fact]
    public async Task FailsWhenItIsCanceledHalfway()
    {
        var subject = UniqueNames.Subject("read");
        await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var events = new List<Event>();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var @event in Store().ReadAsync(Subjects.Exact(subject), cancellationToken: cancellation.Token))
            {
                events.Add(@event);
                await cancellation.CancelAsync();
            }
        });

        Assert.Single(events);
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal($"Reading the subject '{subject}' was canceled.", exception.Message);
    }

    [Fact]
    public async Task FailsWhenTheTokenOfTheEnumerationIsCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var read = new Store(new SilentDatabase().CreateClient(), Source).ReadAsync(Subjects.Exact("/books"), cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in read.WithCancellation(cancellation.Token))
            {
            }
        });

        Assert.Equal("Reading the subject '/books' was canceled.", exception.Message);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNullWhenItIsCalled()
    {
        Assert.Throws<ArgumentNullException>(() => Store().ReadAsync(null!, cancellationToken: TestContext.Current.CancellationToken));
    }

    private Store Store(StoreOptions? options = null) => new(database.Client, Source, options);

    private async Task<(string Subject, string[] Ids)> WriteBooksAsync()
    {
        var subject = UniqueNames.Subject("read");
        var written = await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"), new BookReturned(), new BookBorrowed("john"), new BookReturned());

        return (subject, Ids(written));
    }

    private async Task<string[]> ReadIdsAsync(string subject, ReadOptions options) =>
        Ids(await ReadAllAsync(Store(), Subjects.Exact(subject), options));

    private static async Task<IReadOnlyList<Event>> ReadAllAsync(Store store, Subjects subjects, ReadOptions? options = null) =>
        await ToListAsync(store.ReadAsync(subjects, options, TestContext.Current.CancellationToken));

    private static async Task<IReadOnlyList<Event>> ToListAsync(IAsyncEnumerable<Event> read)
    {
        var events = new List<Event>();
        await foreach (var @event in read)
        {
            events.Add(@event);
        }

        return events;
    }

    private static string[] Ids(IEnumerable<Event> events) => [.. events.Select(@event => @event.Id)];

    private async Task<IReadOnlyList<Event>> WriteAsync(string subject, params IEvent[] events) =>
        await database.Client.WriteEventsAsync(
            events.Select(@event => new EventCandidate(Source, subject, EventTypes.Of(@event), JsonSerializer.SerializeToElement(@event, @event.GetType(), JsonFormat.Options))),
            token: TestContext.Current.CancellationToken);

    public sealed record BookAcquired(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.read.book-acquired";
    }

    public sealed record BookBorrowed(string Reader) : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.read.book-borrowed";
    }

    public sealed record BookReturned : IEvent<BookReturned>
    {
        public static string EventType => "io.architecturekit.test.read.book-returned";
    }
}
