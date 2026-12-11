using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class VerificationTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static readonly State<Book> _bookState =
        new State<Book>(new Book(null))
            .Evolve<BookAcquired>((book, acquired) => book with { Title = acquired.Title });

    private static readonly Decider<AcquireBook, Book> _acquireBook =
        Decider.For(_bookState, (AcquireBook command, Book _) => [new BookAcquired(command.Title)]);

    [Fact]
    public async Task AcceptsWhatTheDatabaseSigned()
    {
        var subject = UniqueNames.Subject("book");
        await WriteAsync(subject, "2001 - A Space Odyssey");
        var key = database.VerificationKey;
        var store = new Store(database.Client, Source, new StoreOptions { SignatureVerificationKey = key });

        // The store keeps a key of its own, so that changing the given one changes nothing.
        Array.Clear(key);

        Assert.Equal(new Book("2001 - A Space Odyssey"), await store.LoadAsync(_bookState, subject, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RejectsAnotherKey()
    {
        var subject = UniqueNames.Subject("book");
        var written = await WriteAsync(subject, "2001 - A Space Odyssey");
        var store = new Store(database.Client, Source, new StoreOptions { SignatureVerificationKey = TestKeys.AnotherVerificationKey });

        var exception = await Assert.ThrowsAsync<UnverifiedException>(() => store.LoadAsync(_bookState, subject, TestContext.Current.CancellationToken));

        Assert.Equal($"The event '{written.Id}' on the subject '{subject}' could not be verified.", exception.Message);
        Assert.NotNull(exception.InnerException);

        // The kit made the failure around the one of the client, so what that one holds does not
        // decide how it is answered (see StatusForTests).
        Assert.True(exception.HasForeignCause);
    }

    // Reading again cannot make an event verifiable, so the run ends rather than tries again.
    [Fact]
    public async Task EndsARunOnAnEventSignedWithAnotherKey()
    {
        var subject = UniqueNames.Subject("book");
        var written = await WriteAsync(subject, "2001 - A Space Odyssey");
        var reconnects = new ConcurrentQueue<Reconnect>();
        var store = new Store(database.Client, Source, new StoreOptions { SignatureVerificationKey = TestKeys.AnotherVerificationKey, ReconnectObserver = reconnects.Enqueue });

        var run = store.StartProjection(Subjects.Exact(subject), Projection.From((_, _) => Task.CompletedTask), cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<UnverifiedException>(() => run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken));
        Assert.Equal($"The event '{written.Id}' on the subject '{subject}' could not be verified.", exception.Message);
        Assert.Empty(reconnects);
    }

    // The database ends every observation, so a run that took the event for verified, or tried
    // again, would read again forever, and waiting for it to end would fail rather than hang.
    [Fact]
    public async Task EndsARunOnAnUnverifiedEventWithoutTryingAgainOrApplyingIt()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events([Tampered()]));
        var reconnects = new ConcurrentQueue<Reconnect>();
        var store = new Store(fakeDatabase.CreateClient(), Source, new StoreOptions { ReconnectObserver = reconnects.Enqueue });
        var applied = new ConcurrentQueue<string>();
        var projection = Projection.From((@event, _) =>
        {
            applied.Enqueue(@event.Id);

            return Task.CompletedTask;
        });

        var run = store.StartProjection(Subjects.Exact("/books/42"), projection, cancellationToken: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<UnverifiedException>(() => run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken));
        Assert.Equal("The event '0' on the subject '/books/42' could not be verified.", exception.Message);
        Assert.Empty(reconnects);
        Assert.Empty(applied);
    }

    [Fact]
    public async Task VerifiesTheEventsItReadsWhenExecuting()
    {
        var subject = UniqueNames.Subject("book");
        var store = new Store(database.Client, Source, new StoreOptions { SignatureVerificationKey = database.VerificationKey });

        // The second command reads, and so verifies, the event of the first.
        await store.ExecuteAsync(_acquireBook, new AcquireBook(subject, "2001 - A Space Odyssey"), TestContext.Current.CancellationToken);
        await store.ExecuteAsync(_acquireBook, new AcquireBook(subject, "2010 - Odyssey Two"), TestContext.Current.CancellationToken);

        Assert.Equal(new Book("2010 - Odyssey Two"), await store.LoadAsync(_bookState, subject, TestContext.Current.CancellationToken));
        Assert.Equal(2, (await ReadAsync(subject)).Count);
    }

    // The command is never decided on, since the state it would be decided on cannot be verified.
    [Fact]
    public async Task RejectsAnotherKeyWhenExecutingAndWritesNothing()
    {
        var subject = UniqueNames.Subject("book");
        var written = await WriteAsync(subject, "2001 - A Space Odyssey");
        var store = new Store(database.Client, Source, new StoreOptions { SignatureVerificationKey = TestKeys.AnotherVerificationKey });

        var exception = await Assert.ThrowsAsync<UnverifiedException>(() => store.ExecuteAsync(_acquireBook, new AcquireBook(subject, "2010 - Odyssey Two"), TestContext.Current.CancellationToken));

        Assert.Equal($"The event '{written.Id}' on the subject '{subject}' could not be verified.", exception.Message);
        Assert.Equal([written.Id], (await ReadAsync(subject)).Select(@event => @event.Id));
    }

    // On a pristine subject, there is nothing to read, and so nothing to verify.
    [Fact]
    public async Task DoesNotVerifyTheEventsItWrites()
    {
        var store = new Store(database.Client, Source, new StoreOptions { SignatureVerificationKey = TestKeys.AnotherVerificationKey });

        var written = await store.ExecuteAsync(_acquireBook, new AcquireBook(UniqueNames.Subject("book"), "2001 - A Space Odyssey"), TestContext.Current.CancellationToken);

        Assert.Single(written);
    }

    [Fact]
    public async Task RejectsAMissingSignature()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events(FakeDatabase.HashedEvents("/books/42", (BookAcquired.EventType, """{"title":"2001"}"""))));
        var store = new Store(fakeDatabase.CreateClient(), Source, new StoreOptions { SignatureVerificationKey = database.VerificationKey });

        await Assert.ThrowsAsync<UnverifiedException>(() => store.LoadAsync(_bookState, "/books/42", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AcceptsWhatTheDatabaseStored()
    {
        var subject = UniqueNames.Subject("book");
        await WriteAsync(subject, "2001 - A Space Odyssey");

        var book = await new Store(database.Client, Source).LoadAsync(_bookState, subject, TestContext.Current.CancellationToken);

        Assert.Equal(new Book("2001 - A Space Odyssey"), book);
    }

    // The fake database chains the hashes of its events as the database does, which the other
    // tests with it rely on.
    [Fact]
    public async Task AcceptsTheEventsOfTheFakeDatabase()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events(FakeDatabase.HashedEvents(
            "/books/42",
            (BookAcquired.EventType, """{"title":"2001"}"""),
            (BookAcquired.EventType, """{"title":"2010"}"""))));

        var book = await new Store(fakeDatabase.CreateClient(), Source).LoadAsync(_bookState, "/books/42", TestContext.Current.CancellationToken);

        Assert.Equal(new Book("2010"), book);
    }

    [Fact]
    public async Task RejectsAHashThatDoesNotMatchWithoutBeingAskedTo()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events([Tampered()]));
        var options = new StoreOptions();
        var store = new Store(fakeDatabase.CreateClient(), Source, options);

        // The store takes the options as they are when it is created.
        options.IsHashVerificationEnabled = false;

        var exception = await Assert.ThrowsAsync<UnverifiedException>(() => store.LoadAsync(_bookState, "/books/42", TestContext.Current.CancellationToken));

        Assert.Equal("The event '0' on the subject '/books/42' could not be verified.", exception.Message);
    }

    [Fact]
    public async Task AcceptsAHashThatDoesNotMatchIfTurnedOff()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events([Tampered()]));
        var store = new Store(fakeDatabase.CreateClient(), Source, new StoreOptions { IsHashVerificationEnabled = false });

        var book = await store.LoadAsync(_bookState, "/books/42", TestContext.Current.CancellationToken);

        Assert.Equal(new Book("2010"), book);
    }

    // An upcaster changes the event, so the event has to be verified as it is stored, before.
    [Fact]
    public async Task VerifiesBeforeTheUpcasters()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events([Tampered()]));
        var isUpcasted = false;
        var state = new State<Book>(new Book(null))
            .Ignore<BookAcquired>()
            .UpcastWith(new Upcasters().Upcast(BookAcquired.EventType, @event =>
            {
                isUpcasted = true;
                return [];
            }));

        await Assert.ThrowsAsync<UnverifiedException>(() => new Store(fakeDatabase.CreateClient(), Source).LoadAsync(state, "/books/42", TestContext.Current.CancellationToken));

        Assert.False(isUpcasted);
    }

    // Checking a signature includes checking the hash, so the two options contradict each other.
    [Fact]
    public void RefusesToTurnOffTheHashVerificationWhileVerifyingSignatures()
    {
        var exception = Assert.Throws<ArgumentException>(() => new Store(database.Client, Source, new StoreOptions
        {
            IsHashVerificationEnabled = false,
            SignatureVerificationKey = database.VerificationKey,
        }));

        Assert.Equal("options", exception.ParamName);
        Assert.StartsWith("The option IsHashVerificationEnabled cannot be turned off while the option SignatureVerificationKey is set, since checking a signature includes checking the hash.", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a")]
    [InlineData("302a300506032b656e032100d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a")]
    [InlineData(TestKeys.Ed25519PkixPrefix + "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a00")]
    public void RefusesAKeyThatIsNotAnEd25519PublicKeyInThePkixFormat(string key)
    {
        var exception = Assert.Throws<ArgumentException>(() => new Store(database.Client, Source, new StoreOptions { SignatureVerificationKey = Convert.FromHexString(key) }));

        Assert.Equal("options", exception.ParamName);
        Assert.StartsWith("The option SignatureVerificationKey needs an Ed25519 public key in the PKIX format.", exception.Message);
    }

    // An event of the fake database whose data was changed after its hash was computed.
    private static string Tampered()
    {
        var events = FakeDatabase.HashedEvents("/books/42", (BookAcquired.EventType, """{"title":"2001"}"""));

        return events[0].Replace("\"title\":\"2001\"", "\"title\":\"2010\"", StringComparison.Ordinal);
    }

    private async Task<Event> WriteAsync(string subject, string title)
    {
        var written = await database.Client.WriteEventsAsync(
            [new EventCandidate(Source, subject, BookAcquired.EventType, JsonSerializer.SerializeToElement(new BookAcquired(title), JsonFormat.Options))],
            token: TestContext.Current.CancellationToken);

        return written[0];
    }

    private async Task<IReadOnlyList<Event>> ReadAsync(string subject)
    {
        return await database.Client
            .ReadEventsAsync(subject, new ReadEventsOptions(Recursive: false), TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    public sealed record Book(string? Title);

    public sealed record AcquireBook(string Subject, string Title) : ICommand
    {
        public IReadOnlyList<Precondition> Preconditions => [Precondition.Unconditionally()];
    }

    public sealed record BookAcquired(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.verification.book-acquired";
    }
}
