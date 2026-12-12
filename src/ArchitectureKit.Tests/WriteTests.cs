using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;
using DatabasePrecondition = EventSourcingDb.Types.Precondition;

namespace ArchitectureKit.Tests;

public class WriteTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        var store = new Store(database.Client, Source);

        Assert.Throws<ArgumentNullException>(() => { _ = store.WriteAsync(null!, [Precondition.Unconditionally()], TestContext.Current.CancellationToken); });
        Assert.Throws<ArgumentNullException>(() => { _ = store.WriteAsync([], null!, TestContext.Current.CancellationToken); });
    }

    [Fact]
    public async Task WritesToSeveralSubjectsAtOnce()
    {
        var first = UniqueNames.Subject("book");
        var second = UniqueNames.Subject("book");

        var written = await new Store(database.Client, Source).WriteAsync(
            [new EventOn(first, new BookAcquired("2001 - A Space Odyssey")), new EventOn(second, new BookAcquired("2010 - Odyssey Two"))],
            [Precondition.OnPristineSubject(first), Precondition.OnPristineSubject(second)],
            TestContext.Current.CancellationToken);

        Assert.Equal([first, second], written.Select(@event => @event.Subject));
        Assert.All(written, @event => Assert.Equal(Source, @event.Source));
        Assert.All(written, @event => Assert.Equal(BookAcquired.EventType, @event.Type));
    }

    [Fact]
    public async Task WritesNothingIfAPreconditionDoesNotHoldAndCallsThatAConflict()
    {
        var first = UniqueNames.Subject("book");
        var second = UniqueNames.Subject("book");
        var store = new Store(database.Client, Source);
        await store.WriteAsync([new EventOn(second, new BookAcquired("2001 - A Space Odyssey"))], [Precondition.Unconditionally()], TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<ConflictException>(() => store.WriteAsync(
            [new EventOn(first, new BookAcquired("2010 - Odyssey Two")), new EventOn(second, new BookAcquired("2061 - Odyssey Three"))],
            [Precondition.OnPristineSubject(first), Precondition.OnPristineSubject(second)],
            TestContext.Current.CancellationToken));

        Assert.Empty(await ReadIdsAsync(first));
        Assert.Single(await ReadIdsAsync(second));
    }

    [Fact]
    public async Task ReportsASchemaViolationAsPermanent()
    {
        await database.Client.RegisterEventSchemaAsync(
            BookCatalogued.EventType,
            JsonDocument.Parse("""{"type":"object","properties":{"number":{"type":"integer"}},"required":["number"]}""").RootElement,
            TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).WriteAsync(
            [new EventOn(UniqueNames.Subject("book"), new BookCatalogued("not a number"))],
            [Precondition.Unconditionally()],
            TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.EventSchemaViolated, Assert.IsType<DbApiException>(exception.InnerException).Code);
    }

    [Fact]
    public async Task WritesNothingForNoEventsButChecksThePreconditionsFirst()
    {
        var fakeDatabase = new FakeDatabase(_ => throw new InvalidOperationException("Nothing must be written."));
        var store = new Store(fakeDatabase.CreateClient(), Source);

        Assert.Empty(await store.WriteAsync([], [Precondition.Unconditionally()], TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<PermanentException>(() => store.WriteAsync([], [], TestContext.Current.CancellationToken));
        Assert.Empty(fakeDatabase.Requests);
    }

    [Fact]
    public async Task WritesNothingWithATokenThatIsCanceled()
    {
        var subject = UniqueNames.Subject("book");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new Store(database.Client, Source).WriteAsync(
            [new EventOn(subject, new BookAcquired("2001 - A Space Odyssey"))],
            [Precondition.Unconditionally()],
            cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal($"Writing to the subject '{subject}' was canceled.", exception.Message);
        Assert.Empty(await ReadIdsAsync(subject));
    }

    public static TheoryData<string, IEnumerable<EventOn>, IEnumerable<Precondition>, string> WritesThatCannotBeHonored => new()
    {
        {
            "no preconditions",
            [new EventOn("/books/42", new BookAcquired("2001"))],
            [],
            "A write declares no preconditions; use Precondition.Unconditionally() to write without any."
        },
        {
            "OnStateRead",
            [new EventOn("/books/42", new BookAcquired("2001"))],
            [Precondition.OnStateRead()],
            "A write reads no state, so Precondition.OnStateRead() has nothing to guard; use OnPristineSubject, OnPopulatedSubject, OnEventId, or Require instead."
        },
        {
            "Unconditionally among others",
            [new EventOn("/books/42", new BookAcquired("2001"))],
            [Precondition.OnPristineSubject("/books/42"), Precondition.Unconditionally()],
            "A write combines Precondition.Unconditionally() with other preconditions."
        },
        {
            "a precondition that is null",
            [new EventOn("/books/42", new BookAcquired("2001"))],
            [Precondition.OnPristineSubject("/books/42"), null!],
            "A write declares a precondition that is null."
        },
        {
            "Unconditionally after an ID that is not a revision",
            [new EventOn("/books/42", new BookAcquired("2001"))],
            [Precondition.OnEventId("/books/42", "abc"), Precondition.Unconditionally()],
            "A write combines Precondition.Unconditionally() with other preconditions."
        },
        {
            "a precondition that is null after an ID that is not a revision",
            [new EventOn("/books/42", new BookAcquired("2001"))],
            [Precondition.OnEventId("/books/42", "abc"), null!],
            "A write declares a precondition that is null."
        },
        {
            "OnStateRead after an ID that is not a revision",
            [new EventOn("/books/42", new BookAcquired("2001"))],
            [Precondition.OnEventId("/books/42", "abc"), Precondition.OnStateRead()],
            "A write reads no state, so Precondition.OnStateRead() has nothing to guard; use OnPristineSubject, OnPopulatedSubject, OnEventId, or Require instead."
        },
        {
            "an event without a subject",
            [new EventOn(null!, new BookAcquired("2001"))],
            [Precondition.Unconditionally()],
            "The event at index 0 of a write needs a subject and an event."
        },
        {
            "an event with an empty subject",
            [new EventOn("", new BookAcquired("2001"))],
            [Precondition.Unconditionally()],
            "The event at index 0 of a write needs a subject and an event."
        },
        {
            "a subject without an event",
            [new EventOn("/books/42", null!)],
            [Precondition.Unconditionally()],
            "The event at index 0 of a write needs a subject and an event."
        },
        {
            "an event that is null after another",
            [new EventOn("/books/42", new BookAcquired("2001")), null!],
            [Precondition.Unconditionally()],
            "The event at index 1 of a write needs a subject and an event."
        },
    };

    [Theory]
    [MemberData(nameof(WritesThatCannotBeHonored))]
    public async Task RefusesWhatItCannotHonorWithoutWritingAnything(string name, IEnumerable<EventOn> events, IEnumerable<Precondition> preconditions, string message)
    {
        _ = name;
        var fakeDatabase = new FakeDatabase(_ => throw new InvalidOperationException("Nothing must be written."));

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(fakeDatabase.CreateClient(), Source).WriteAsync(events, preconditions, TestContext.Current.CancellationToken));

        Assert.Equal(message, exception.Message);
        Assert.Empty(fakeDatabase.Requests);
    }

    [Fact]
    public async Task RefusesAnEventIdThatIsNotARevisionWithoutWritingAnything()
    {
        var fakeDatabase = new FakeDatabase(_ => throw new InvalidOperationException("Nothing must be written."));

        var exception = await Assert.ThrowsAsync<NotARevisionException>(() => new Store(fakeDatabase.CreateClient(), Source).WriteAsync(
            [new EventOn("/books/42", new BookAcquired("2001"))],
            [Precondition.OnEventId("/books/42", "latest")],
            TestContext.Current.CancellationToken));

        Assert.Equal("latest", exception.Revision);
        Assert.Empty(fakeDatabase.Requests);
    }

    [Fact]
    public async Task RefusesTheFirstEventIdThatIsNotARevisionWithoutWritingAnything()
    {
        var fakeDatabase = new FakeDatabase(_ => throw new InvalidOperationException("Nothing must be written."));

        var exception = await Assert.ThrowsAsync<NotARevisionException>(() => new Store(fakeDatabase.CreateClient(), Source).WriteAsync(
            [new EventOn("/books/42", new BookAcquired("2001"))],
            [
                Precondition.OnEventId("/books/42", "7"),
                Precondition.OnPopulatedSubject("/books/42"),
                Precondition.OnEventId("/books/23", "abc"),
                Precondition.OnEventId("/books/42", "xyz"),
            ],
            TestContext.Current.CancellationToken));

        Assert.Equal("abc", exception.Revision);
        Assert.Empty(fakeDatabase.Requests);
    }

    [Fact]
    public async Task WritesOnlyIfTheSubjectIsOnTheGivenEvent()
    {
        var subject = UniqueNames.Subject("book");
        var store = new Store(database.Client, Source);
        var seeded = await store.WriteAsync(
            [new EventOn(subject, new BookAcquired("2001 - A Space Odyssey")), new EventOn(subject, new BookAcquired("2010 - Odyssey Two"))],
            [Precondition.Unconditionally()],
            TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<ConflictException>(() => store.WriteAsync(
            [new EventOn(subject, new BookAcquired("2061 - Odyssey Three"))],
            [Precondition.OnEventId(subject, seeded[0].Id)],
            TestContext.Current.CancellationToken));
        var written = await store.WriteAsync(
            [new EventOn(subject, new BookAcquired("3001 - The Final Odyssey"))],
            [Precondition.OnEventId(subject, seeded[1].Id)],
            TestContext.Current.CancellationToken);

        Assert.Equal([seeded[0].Id, seeded[1].Id, written[0].Id], await ReadIdsAsync(subject));
    }

    public static TheoryData<IEvent, bool> WritesThatCannotBeEncoded
    {
        get
        {
            var data = new TheoryData<IEvent, bool>();
            foreach (var @event in new IEvent[] { new BookMeasured(double.NaN), new BookMeasured(double.PositiveInfinity), new BookNoted(Cycle()) })
            {
                foreach (var isCanceled in new[] { false, true })
                {
                    data.Add(@event, isCanceled);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(WritesThatCannotBeEncoded))]
    public async Task RefusesDataThatCannotBeEncodedAsPermanentAndWritesNoneOfTheEvents(IEvent @event, bool isCanceled)
    {
        var fakeDatabase = new FakeDatabase(_ => throw new InvalidOperationException("Nothing must be written."));
        using var cancellation = new CancellationTokenSource();
        if (isCanceled)
        {
            await cancellation.CancelAsync();
        }

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(fakeDatabase.CreateClient(), Source).WriteAsync(
            [new EventOn("/books/1", new BookAcquired("2001")), new EventOn("/books/2", @event)],
            [Precondition.Unconditionally()],
            cancellation.Token));

        Assert.Equal($"Refusing to write an event of the type '{EventTypes.Of(@event)}' to the subject '/books/2', since its data cannot be written as JSON.", exception.Message);
        Assert.NotNull(exception.InnerException);
        Assert.Empty(fakeDatabase.Requests);
    }

    [Fact]
    public async Task RefusesAnEventWhoseConverterFailsAsPermanentKeepsTheFailureAndWritesNoneOfTheEvents()
    {
        var fakeDatabase = new FakeDatabase(_ => throw new InvalidOperationException("Nothing must be written."));

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(fakeDatabase.CreateClient(), Source).WriteAsync(
            [new EventOn("/books/1", new BookAcquired("2001")), new EventOn("/books/2", new BookAppraised(new Unwritable()))],
            [Precondition.Unconditionally()],
            TestContext.Current.CancellationToken));

        Assert.Equal($"Refusing to write an event of the type '{BookAppraised.EventType}' to the subject '/books/2', since its data cannot be written as JSON.", exception.Message);
        var failure = Assert.IsType<InvalidOperationException>(exception.InnerException);
        Assert.Equal(UnwritableConverter.Refusal, failure.Message);
        Assert.Empty(fakeDatabase.Requests);
    }

    // System.Text.Json writes neither fields nor the items of a value tuple, so the data of such an
    // event would be written incompletely, without an error, also if its schema was never derived.
    [Fact]
    public async Task RefusesAnEventWhoseDataIsKeptInFieldsAndWritesNoneOfTheEvents()
    {
        var fakeDatabase = new FakeDatabase(_ => throw new InvalidOperationException("Nothing must be written."));

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(fakeDatabase.CreateClient(), Source).WriteAsync(
            [new EventOn("/books/1", new BookAcquired("2001")), new EventOn("/books/2", new BookPriced(new Price(10, "EUR")))],
            [Precondition.Unconditionally()],
            TestContext.Current.CancellationToken));

        Assert.Equal($"Refusing to write an event of the type '{BookPriced.EventType}' to the subject '/books/2', since its data cannot be written as JSON.", exception.Message);
        var failure = Assert.IsType<InvalidOperationException>(exception.InnerException);
        Assert.Equal("The type 'ArchitectureKit.Tests.WriteTests.Price' keeps its data in fields, which are not written; use properties instead, or mark the fields with [JsonInclude].", failure.Message);
        Assert.Empty(fakeDatabase.Requests);
    }

    [Fact]
    public async Task RefusesAnEventWithAValueTupleAndWritesNoneOfTheEvents()
    {
        var fakeDatabase = new FakeDatabase(_ => throw new InvalidOperationException("Nothing must be written."));

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(fakeDatabase.CreateClient(), Source).WriteAsync(
            [new EventOn("/books/1", new BookAcquired("2001")), new EventOn("/books/2", new BookSized((24, 16)))],
            [Precondition.Unconditionally()],
            TestContext.Current.CancellationToken));

        Assert.Equal($"Refusing to write an event of the type '{BookSized.EventType}' to the subject '/books/2', since its data cannot be written as JSON.", exception.Message);
        var failure = Assert.IsType<InvalidOperationException>(exception.InnerException);
        Assert.Equal("The type 'System.ValueTuple<System.Int32, System.Int32>' is a value tuple, whose items are not written; use a record instead.", failure.Message);
        Assert.Empty(fakeDatabase.Requests);
    }

    // Only writing is refused, so that an event that was written as {} before can still be read.
    [Fact]
    public void ReadsAnEventWhoseDataIsKeptInFields()
    {
        var @event = JsonSerializer.Deserialize<BookPriced>("""{"price":{}}""", JsonFormat.Options);

        Assert.NotNull(@event);
        Assert.Equal(default, @event.Price);
    }

    [Fact]
    public async Task StoresTheDataAsTheKitWritesIt()
    {
        var subject = UniqueNames.Subject("book");
        var written = await new Store(database.Client, Source).WriteAsync(
            [new EventOn(subject, new BookAcquired("<2001> & \"A Space Odyssey\""))],
            [Precondition.Unconditionally()],
            TestContext.Current.CancellationToken);

        var stored = await database.Client.ReadEventsAsync(subject, new ReadEventsOptions(Recursive: false), TestContext.Current.CancellationToken).SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(written[0].Id, stored.Id);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(new BookAcquired("<2001> & \"A Space Odyssey\""), JsonFormat.Options), stored.Data));
    }

    [Fact]
    public async Task KeepsItsCategoryIfTheDatabaseCannotBeReached()
    {
        var exception = await Assert.ThrowsAsync<TransientException>(() => new Store(new UnreachableDatabase().CreateClient(), Source).WriteAsync(
            [new EventOn("/books/1", new BookAcquired("2001")), new EventOn("/books/2", new BookAcquired("2010"))],
            [Precondition.Unconditionally()],
            TestContext.Current.CancellationToken));

        Assert.Equal("Writing 2 events, the first one to the subject '/books/1', failed.", exception.Message);
    }

    [Fact]
    public async Task LeavesTheOutcomeUnknownIfNoAnswerSaysThatNothingWasWritten()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.InternalServerError, "internal server error"));

        var exception = await Assert.ThrowsAsync<OutcomeUnknownException>(() => new Store(fakeDatabase.CreateClient(), Source).WriteAsync(
            [new EventOn("/books/1", new BookAcquired("2001")), new EventOn("/books/2", new BookAcquired("2010"))],
            [Precondition.Unconditionally()],
            TestContext.Current.CancellationToken));

        Assert.Equal("The outcome of writing 2 events, the first one to the subject '/books/1', is unknown, since its events may have been stored.", exception.Message);
    }

    [Fact]
    public async Task FinishesAWriteThatHasBegunAlthoughTheTokenIsCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        var fakeDatabase = new FakeDatabase(_ =>
        {
            cancellation.Cancel();
            return FakeDatabase.Events(FakeDatabase.HashedEvents("/books/42", (BookAcquired.EventType, """{"title":"2001"}""")));
        });

        var written = await new Store(fakeDatabase.CreateClient(), Source).WriteAsync(
            [new EventOn("/books/42", new BookAcquired("2001"))],
            [Precondition.Unconditionally()],
            cancellation.Token);

        Assert.Single(written);
    }

    [Fact]
    public async Task FailsPermanentlyWithoutSendingAWriteThatTheDatabaseDoesNotSupport()
    {
        var fakeDatabase = new FakeDatabase("v1", _ => throw new InvalidOperationException("The write must not arrive."));

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(fakeDatabase.CreateClient(), Source).WriteAsync(
            [new EventOn("/books/42", new BookAcquired("2001"))],
            [Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition("/books", new PreconditionOptions(Recursive: true)))],
            TestContext.Current.CancellationToken));

        Assert.IsType<IncompatibleServerException>(exception.InnerException);
        Assert.Empty(fakeDatabase.Requests);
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

    public sealed record BookAcquired(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.write.book-acquired";
    }

    public sealed record BookMeasured(double Height) : IEvent<BookMeasured>
    {
        public static string EventType => "io.architecturekit.test.write.book-measured";
    }

    public sealed record BookCatalogued(string Number) : IEvent<BookCatalogued>
    {
        public static string EventType => "io.architecturekit.test.write.book-catalogued";
    }

    public sealed record BookNoted(object Note) : IEvent<BookNoted>
    {
        public static string EventType => "io.architecturekit.test.write.book-noted";
    }

    public sealed record BookPriced(Price Price) : IEvent<BookPriced>
    {
        public static string EventType => "io.architecturekit.test.write.book-priced";
    }

    public readonly struct Price(decimal amount, string currency)
    {
        public readonly decimal Amount = amount;

        public readonly string Currency = currency;
    }

    public sealed record BookSized((int Height, int Width) Dimensions) : IEvent<BookSized>
    {
        public static string EventType => "io.architecturekit.test.write.book-sized";
    }

    internal sealed record BookAppraised(Unwritable Value) : IEvent<BookAppraised>
    {
        public static string EventType => "io.architecturekit.test.write.book-appraised";
    }

    public sealed class Node
    {
        public Node? Next { get; set; }
    }
}
