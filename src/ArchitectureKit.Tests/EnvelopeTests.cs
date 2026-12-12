using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class EnvelopeTests(DatabaseFixture database)
{
    private const string TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

    private const string TraceState = "rojo=00f067aa0ba902b7";

    private static readonly DateTimeOffset _time = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DecodesTheDataAndTheMetadataOfAnEvent()
    {
        var envelope = Envelope.Decode<BookAcquired>(Stored(BookAcquired.EventType, """{"title":"2001"}"""));

        Assert.Equal(new BookAcquired("2001"), envelope.Data);
        Assert.Equal("42", envelope.Id);
        Assert.Equal(0, envelope.Part);
        Assert.Equal(_time, envelope.Time);
        Assert.Equal("https://architecturekit.test", envelope.Source);
        Assert.Equal("/books/42", envelope.Subject);
        Assert.Equal(BookAcquired.EventType, envelope.Type);
        Assert.Equal(TraceParent, envelope.TraceParent);
        Assert.Equal(TraceState, envelope.TraceState);
    }

    // Decoding into the wrong type would otherwise leave its properties empty without a word.
    [Fact]
    public void RefusesAnEventOfAnotherType()
    {
        var exception = Assert.Throws<PermanentException>(() => Envelope.Decode<BookBorrowed>(Stored(BookAcquired.EventType, """{"title":"2001"}""")));

        Assert.Equal($"The event '42' has the type '{BookAcquired.EventType}', not '{BookBorrowed.EventType}'.", exception.Message);
    }

    [Theory]
    [InlineData("""{"title":7}""")]
    [InlineData("null")]
    public void RefusesDataThatCannotBeRead(string data)
    {
        var exception = Assert.Throws<PermanentException>(() => Envelope.Decode<BookAcquired>(Stored(BookAcquired.EventType, data)));

        Assert.Equal($"The data of the event '42' of the type '{BookAcquired.EventType}' cannot be read.", exception.Message);
        Assert.IsType<JsonException>(exception.InnerException, exactMatch: false);
    }

    // The ID of an envelope is the revision of the event, which a view compares; the database never
    // hands out another one.
    [Fact]
    public void RefusesAnEventWhoseIdIsNotARevision()
    {
        var exception = Assert.Throws<PermanentException>(() => Envelope.Decode<BookAcquired>(Stored(BookAcquired.EventType, """{"title":"2001"}""", eventId: "abc")));

        Assert.Equal("The event 'abc' on the subject '/books/42' has an ID that is not a revision.", exception.Message);
        Assert.IsType<NotARevisionException>(exception.InnerException);
    }

    [Fact]
    public async Task DecodesTheEventsThatExecuteReturns()
    {
        var subject = UniqueNames.Subject("envelope");
        var state = new State<int>(0).Evolve<BookAcquired>((count, _) => count + 1);
        var decider = Decider.For(state, (AcquireBook command, int _) => (IReadOnlyList<IEvent>)[new BookAcquired(command.Title)]);

        var written = await new Store(database.Client, "https://architecturekit.test").ExecuteAsync(decider, new AcquireBook(subject, "2010"), TestContext.Current.CancellationToken);
        var envelope = Envelope.Decode<BookAcquired>(Assert.Single(written));

        Assert.Equal(new BookAcquired("2010"), envelope.Data);
        Assert.Equal(written[0].Id, envelope.Id);
        Assert.Equal(subject, envelope.Subject);
    }

    // A projection that takes events as they are stored hands them to a view in an envelope of
    // their own.
    [Fact]
    public void WrapsAnEventAsItIsStored()
    {
        var stored = Stored(BookAcquired.EventType, """{"title":"2001"}""");

        var envelope = Envelope.Of(stored);

        Assert.Same(stored, envelope.Data);
        Assert.Equal("42", envelope.Id);
        Assert.Equal(0, envelope.Part);
        Assert.Equal(_time, envelope.Time);
        Assert.Equal("https://architecturekit.test", envelope.Source);
        Assert.Equal("/books/42", envelope.Subject);
        Assert.Equal(BookAcquired.EventType, envelope.Type);
        Assert.Equal(TraceParent, envelope.TraceParent);
        Assert.Equal(TraceState, envelope.TraceState);
    }

    [Fact]
    public void RefusesToWrapAnEventWhoseIdIsNotARevision()
    {
        var exception = Assert.Throws<PermanentException>(() => Envelope.Of(Stored(BookAcquired.EventType, """{"title":"2001"}""", eventId: "")));

        Assert.Equal("The event '' on the subject '/books/42' has an ID that is not a revision.", exception.Message);
        Assert.Equal("", Assert.IsType<NotARevisionException>(exception.InnerException).Revision);
    }

    // An envelope is a public record, so that a test can build one, also for a later part of a split
    // event, and compare it.
    [Fact]
    public void CanBeBuiltAndComparedAsARecord()
    {
        var envelope = new Envelope<BookAcquired>
        {
            Id = "42",
            Time = _time,
            Source = "https://architecturekit.test",
            Subject = "/books/42",
            Type = BookAcquired.EventType,
            Data = new BookAcquired("2001"),
        };

        Assert.Equal(0, envelope.Part);
        Assert.Null(envelope.TraceParent);
        Assert.Null(envelope.TraceState);
        Assert.Equal(1, (envelope with { Part = 1 }).Part);
        Assert.Equal(envelope, envelope with { });
        Assert.NotEqual(envelope, envelope with { Part = 1 });
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => Envelope.Decode<BookAcquired>(null!));
        Assert.Throws<ArgumentNullException>(() => Envelope.Of(null!));
    }

    private static Event Stored(string type, string data, string eventId = "42") =>
        EventSourcingDbModelFactory.Event(
            id: eventId,
            time: _time,
            source: "https://architecturekit.test",
            subject: "/books/42",
            type: type,
            data: JsonSerializer.Deserialize<JsonElement>(data),
            traceParent: TraceParent,
            traceState: TraceState);

    public sealed record AcquireBook(string Subject, string Title) : ICommand
    {
        public IReadOnlyList<Precondition> Preconditions => [Precondition.Unconditionally()];
    }

    public sealed record BookAcquired(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.envelope.book-acquired";
    }

    public sealed record BookBorrowed(string Reader) : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.envelope.book-borrowed";
    }
}
