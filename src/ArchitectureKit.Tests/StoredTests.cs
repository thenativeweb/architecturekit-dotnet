using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArchitectureKit.Testing;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class StoredTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CarriesWhatADatabaseWould()
    {
        var stored = Stored.Event("/books/42", "7", new BookAcquired("2001"));

        Assert.Equal("7", stored.Id);
        Assert.Equal("/books/42", stored.Subject);
        Assert.Equal("io.architecturekit.test.stored.book-acquired", stored.Type);
        Assert.Equal("https://architecturekit.test", stored.Source);
        Assert.Equal(DateTimeOffset.UnixEpoch, stored.Time);
        Assert.Equal("1.0", stored.SpecVersion);
        Assert.Equal("application/json", stored.DataContentType);
        Assert.Equal("""{"title":"2001"}""", stored.Data.GetRawText());
        Assert.Equal(string.Empty, stored.Hash);
        Assert.Equal(string.Empty, stored.PredecessorHash);
        Assert.Null(stored.TraceParent);
        Assert.Null(stored.TraceState);
        Assert.Null(stored.Signature);
    }

    // The data is written as the store writes it, so that a state reads a stored event as it reads
    // one from the database: with property names in camelCase, and with null written out.
    [Fact]
    public void WritesTheDataAsTheStoreDoes()
    {
        var stored = Stored.Event("/books/42", "0", new BookAcquired(null));

        Assert.Equal("""{"title":null}""", stored.Data.GetRawText());
    }

    [Fact]
    public void CarriesAnOlderShapeAsADatabaseWould()
    {
        var stored = Stored.Event("/books/42", "3", "io.architecturekit.test.stored.book-acquired.v1", JsonNode.Parse("""{"name":"2001"}""")!);

        Assert.Equal("3", stored.Id);
        Assert.Equal("io.architecturekit.test.stored.book-acquired.v1", stored.Type);
        Assert.Equal("""{"name":"2001"}""", stored.Data.GetRawText());
        Assert.Equal("https://architecturekit.test", stored.Source);
        Assert.Equal(DateTimeOffset.UnixEpoch, stored.Time);
    }

    [Fact]
    public void RefusesAnEventWhoseDataCannotBeWrittenAsJson()
    {
        var exception = Assert.Throws<ArgumentException>(() => Stored.Event("/books/42", "0", new Unwritable(() => { })));

        Assert.Equal("event", exception.ParamName);
        Assert.StartsWith("The data of an event of the type 'io.architecturekit.test.stored.unwritable' cannot be written as JSON.", exception.Message, StringComparison.Ordinal);
        Assert.IsType<NotSupportedException>(exception.InnerException);
    }

    [Fact]
    public void NumbersFromZero()
    {
        var stored = Stored.Events("/books/42", new BookAcquired("2001"), new BookBorrowed("jane"), new BookReturned());

        Assert.Equal(["0", "1", "2"], stored.Select(@event => @event.Id));
        Assert.All(stored, @event => Assert.Equal("/books/42", @event.Subject));
        Assert.All(stored, @event => Assert.Equal(DateTimeOffset.UnixEpoch, @event.Time));
        Assert.Equal(
            ["io.architecturekit.test.stored.book-acquired", "io.architecturekit.test.stored.book-borrowed", "io.architecturekit.test.stored.book-returned"],
            stored.Select(@event => @event.Type));
    }

    [Fact]
    public void NumbersFromTheGivenIdAndTimesAMinuteApart()
    {
        var stored = Stored.EventsAt("/books/42", 5, _at, new BookAcquired("2001"), new BookBorrowed("jane"), new BookReturned());

        Assert.Equal(["5", "6", "7"], stored.Select(@event => @event.Id));
        Assert.Equal([_at, _at.AddMinutes(1), _at.AddMinutes(2)], stored.Select(@event => @event.Time));
    }

    [Fact]
    public void NumbersUpToTheLargestRevision()
    {
        var stored = Stored.EventsAt("/books/42", long.MaxValue, _at, new BookAcquired("2001"));

        Assert.Equal("9223372036854775807", Assert.Single(stored).Id);
    }

    [Fact]
    public void RefusesIdsBeyondTheLargestRevision()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => Stored.EventsAt("/books/42", long.MaxValue, _at, new BookAcquired("2001"), new BookReturned()));

        Assert.Equal("firstId", exception.ParamName);
        Assert.StartsWith("The events need IDs up to 9223372036854775808, which is beyond the largest revision.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RefusesANegativeId()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => Stored.EventsAt("/books/42", -1, _at, new BookAcquired("2001")));

        Assert.Equal("firstId", exception.ParamName);
    }

    [Fact]
    public void HandsOutEventsThatAStateReplays()
    {
        var state = new State<int>(0)
            .Ignore<BookAcquired>()
            .Evolve<BookBorrowed>((count, _) => count + 1)
            .Evolve<BookReturned>((count, _) => count);

        var count = state.ReplayStored(Stored.Events("/books/42", new BookAcquired("2001"), new BookBorrowed("jane"), new BookReturned(), new BookBorrowed("john")));

        Assert.Equal(2, count);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        var @event = new BookAcquired("2001");
        var data = JsonNode.Parse("{}")!;

        Assert.Throws<ArgumentNullException>(() => Stored.Event(null!, "0", @event));
        Assert.Throws<ArgumentNullException>(() => Stored.Event("/books/42", null!, @event));
        Assert.Throws<ArgumentNullException>(() => Stored.Event("/books/42", "0", (IEvent)null!));
        Assert.Throws<ArgumentNullException>(() => Stored.Event(null!, "0", "io.architecturekit.test.stored.book-acquired", data));
        Assert.Throws<ArgumentNullException>(() => Stored.Event("/books/42", null!, "io.architecturekit.test.stored.book-acquired", data));
        Assert.Throws<ArgumentNullException>(() => Stored.Event("/books/42", "0", null!, data));
        Assert.Throws<ArgumentNullException>(() => Stored.Event("/books/42", "0", "io.architecturekit.test.stored.book-acquired", null!));
        Assert.Throws<ArgumentNullException>(() => Stored.Events(null!, @event));
        Assert.Throws<ArgumentNullException>(() => Stored.Events("/books/42", (IEnumerable<IEvent>)null!));
        Assert.Throws<ArgumentNullException>(() => Stored.EventsAt(null!, 0, _at, @event));
        Assert.Throws<ArgumentNullException>(() => Stored.EventsAt("/books/42", 0, _at, (IEnumerable<IEvent>)null!));
        Assert.Throws<ArgumentNullException>(() => Stored.Envelope(null!, "0", @event));
        Assert.Throws<ArgumentNullException>(() => Stored.Envelope("/books/42", null!, @event));
        Assert.Throws<ArgumentNullException>(() => Stored.Envelope<BookAcquired>("/books/42", "0", null!));
    }

    // An envelope is what a projection hands to a view, so a test can apply an event to a view
    // directly.
    [Fact]
    public void WrapsAnEventInAnEnvelopeAsAProjectionWould()
    {
        var acquired = new BookAcquired("2001");

        var envelope = Stored.Envelope("/books/42", "7", acquired);

        Assert.Equal(
            new Envelope<BookAcquired>
            {
                Id = "7",
                Part = 0,
                Time = DateTimeOffset.UnixEpoch,
                Source = "https://architecturekit.test",
                Subject = "/books/42",
                Type = BookAcquired.EventType,
                TraceParent = null,
                TraceState = null,
                Data = acquired,
            },
            envelope);
        Assert.Same(acquired, envelope.Data);
    }

    // The ID of an envelope is the revision of the event, which a view compares.
    [Fact]
    public void RefusesAnEnvelopeWhoseIdIsNotARevision()
    {
        var exception = Assert.Throws<NotARevisionException>(() => Stored.Envelope("/books/42", "abc", new BookAcquired("2001")));

        Assert.Equal("abc", exception.Revision);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesAnEventThatIsNull()
    {
        var exception = Assert.Throws<ArgumentException>(() => Stored.Events("/books/42", new BookAcquired("2001"), null!));
        var exceptionAt = Assert.Throws<ArgumentException>(() => Stored.EventsAt("/books/42", 0, _at, null!, new BookAcquired("2001")));

        Assert.Equal("events", exception.ParamName);
        Assert.StartsWith("The events hold an event that is null.", exception.Message, StringComparison.Ordinal);
        Assert.Equal("events", exceptionAt.ParamName);
    }

    public sealed record BookAcquired(string? Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.stored.book-acquired";
    }

    public sealed record BookBorrowed(string ReaderId) : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.stored.book-borrowed";
    }

    public sealed record BookReturned : IEvent<BookReturned>
    {
        public static string EventType => "io.architecturekit.test.stored.book-returned";
    }

    // System.Text.Json writes no delegates, so the data of this event cannot be written as JSON.
    public sealed record Unwritable(Action Callback) : IEvent<Unwritable>
    {
        public static string EventType => "io.architecturekit.test.stored.unwritable";
    }
}
