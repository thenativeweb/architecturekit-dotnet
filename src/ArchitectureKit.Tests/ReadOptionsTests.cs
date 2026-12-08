using System;
using Xunit;

namespace ArchitectureKit.Tests;

public class ReadOptionsTests
{
    private const string Largest = "9223372036854775807";

    private const string BeforeLargest = "9223372036854775806";

    private const string EventType = "io.architecturekit.test.read-options.shelf-reset";

    private static readonly LowerBound _fromLatest = LowerBound.FromLatestEvent("/books/42", EventType, IfLatestEventIsMissing.ReadEverything);

    // Bounds that leave room for an event: a lower bound alone, since events can still come, an
    // upper bound alone, unless it lies before the first event, and bounds in the right order.
    public static TheoryData<LowerBound?, UpperBound?> RoomyBounds => new()
    {
        { null, null },
        { LowerBound.FromEvent("2"), null },
        { LowerBound.AfterEvent("2"), null },
        { null, UpperBound.UpToEvent("0") },
        { null, UpperBound.BeforeEvent("1") },
        { LowerBound.FromEvent("0"), UpperBound.UpToEvent(Largest) },
        { LowerBound.FromEvent("1"), UpperBound.UpToEvent("1") },
        { LowerBound.FromEvent("1"), UpperBound.UpToEvent("2") },
        { LowerBound.FromEvent("1"), UpperBound.BeforeEvent("2") },
        { LowerBound.AfterEvent("0"), UpperBound.UpToEvent("1") },
        { LowerBound.AfterEvent("0"), UpperBound.BeforeEvent("2") },
        { _fromLatest, null },
        { _fromLatest, UpperBound.UpToEvent("0") },
        { _fromLatest, UpperBound.BeforeEvent("1") },
        { LowerBound.AfterEvent(BeforeLargest), null },
        { null, UpperBound.BeforeEvent(Largest) },
        { LowerBound.FromEvent(Largest), UpperBound.UpToEvent(Largest) },
        { LowerBound.AfterEvent(BeforeLargest), UpperBound.UpToEvent(Largest) },
    };

    // Bounds that leave no room for an event, with the range the refusal names. The IDs are named
    // as they are given, with leading zeros. The lower bound of FromLatestEvent is not known
    // before the database is asked, so only a range that is empty from the first event on is
    // refused with it. The range after the largest revision starts at 2^63, which still fits the
    // numbers the bounds are compared as, but which no event can ever reach.
    public static TheoryData<LowerBound?, UpperBound?, string> EmptyBounds => new()
    {
        { LowerBound.AfterEvent(Largest), null, $"after '{Largest}'" },
        { LowerBound.AfterEvent($"0{Largest}"), null, $"after '0{Largest}'" },
        { LowerBound.AfterEvent(Largest), UpperBound.UpToEvent(Largest), $"after '{Largest}' and up to '{Largest}'" },
        { LowerBound.AfterEvent(Largest), UpperBound.BeforeEvent(Largest), $"after '{Largest}' and before '{Largest}'" },
        { LowerBound.FromEvent(Largest), UpperBound.BeforeEvent(Largest), $"from '{Largest}' and before '{Largest}'" },
        { LowerBound.AfterEvent(Largest), UpperBound.BeforeEvent("0"), $"after '{Largest}' and before '0'" },
        { null, UpperBound.BeforeEvent("0"), "before '0'" },
        { LowerBound.FromEvent("2"), UpperBound.UpToEvent("1"), "from '2' up to '1'" },
        { LowerBound.FromEvent("1"), UpperBound.BeforeEvent("1"), "from '1' and before '1'" },
        { LowerBound.FromEvent("2"), UpperBound.BeforeEvent("1"), "from '2' and before '1'" },
        { LowerBound.FromEvent("0"), UpperBound.BeforeEvent("0"), "from '0' and before '0'" },
        { LowerBound.AfterEvent("1"), UpperBound.UpToEvent("1"), "after '1' and up to '1'" },
        { LowerBound.AfterEvent("2"), UpperBound.UpToEvent("1"), "after '2' and up to '1'" },
        { LowerBound.AfterEvent("0"), UpperBound.BeforeEvent("1"), "after '0' and before '1'" },
        { LowerBound.AfterEvent("1"), UpperBound.BeforeEvent("1"), "after '1' and before '1'" },
        { LowerBound.AfterEvent("5"), UpperBound.BeforeEvent("0"), "after '5' and before '0'" },
        { LowerBound.AfterEvent("007"), UpperBound.BeforeEvent("8"), "after '007' and before '8'" },
        { _fromLatest, UpperBound.BeforeEvent("0"), "before '0'" },
    };

    public static TheoryData<string> NotRevisions => ["", "abc", "-1", "1.5", " 1", "9223372036854775808"];

    [Theory]
    [MemberData(nameof(RoomyBounds))]
    public void AcceptsBoundsThatLeaveRoomForAnEvent(LowerBound? lowerBound, UpperBound? upperBound)
    {
        new ReadOptions { LowerBound = lowerBound, UpperBound = upperBound }.Check();

        // FromLatestEvent is read oldest first only (see below).
        if (lowerBound != _fromLatest)
        {
            new ReadOptions { LowerBound = lowerBound, UpperBound = upperBound, Order = ReadOrder.NewestFirst }.Check();
        }
    }

    [Theory]
    [MemberData(nameof(EmptyBounds))]
    public void RefusesBoundsThatLeaveNoRoomForAnEventNamingTheRange(LowerBound? lowerBound, UpperBound? upperBound, string range)
    {
        AssertEmpty(new ReadOptions { LowerBound = lowerBound, UpperBound = upperBound }, range);

        if (lowerBound != _fromLatest)
        {
            AssertEmpty(new ReadOptions { LowerBound = lowerBound, UpperBound = upperBound, Order = ReadOrder.NewestFirst }, range);
        }
    }

    [Theory]
    [MemberData(nameof(NotRevisions))]
    public void RefusesAnIdThatIsNotARevision(string eventId)
    {
        AssertNotARevision(new ReadOptions { LowerBound = LowerBound.FromEvent(eventId) }, eventId);
        AssertNotARevision(new ReadOptions { LowerBound = LowerBound.AfterEvent(eventId) }, eventId);
        AssertNotARevision(new ReadOptions { UpperBound = UpperBound.UpToEvent(eventId) }, eventId);
        AssertNotARevision(new ReadOptions { UpperBound = UpperBound.BeforeEvent(eventId) }, eventId);
    }

    // The IDs are checked before the range, which cannot be told without them, and the lower bound
    // is checked first.
    [Fact]
    public void RefusesTheLowerBoundFirstAndAnIdThatIsNotARevisionBeforeTheRange()
    {
        AssertNotARevision(new ReadOptions { LowerBound = LowerBound.AfterEvent("abc"), UpperBound = UpperBound.UpToEvent("xyz") }, "abc");
        AssertNotARevision(new ReadOptions { LowerBound = LowerBound.FromEvent("5"), UpperBound = UpperBound.BeforeEvent("abc") }, "abc");
        AssertNotARevision(new ReadOptions { LowerBound = LowerBound.AfterEvent("abc"), UpperBound = UpperBound.BeforeEvent("0") }, "abc");
    }

    // A contradiction is a mistake in the code, so it is refused before the IDs, which may come
    // from a caller, so that it is never hidden behind one of those.
    [Fact]
    public void RefusesToReadFromTheLatestEventOfATypeNewestFirstBeforeItChecksTheIds()
    {
        var options = new ReadOptions { LowerBound = _fromLatest, UpperBound = UpperBound.BeforeEvent("abc"), Order = ReadOrder.NewestFirst };

        var exception = Assert.Throws<ArgumentException>(options.Check);

        Assert.Null(exception.ParamName);
        Assert.Equal(
            $"The database reads from the latest event of a type only oldest first, but the read options have FromLatestEvent('/books/42', '{EventType}') and NewestFirst.",
            exception.Message);
    }

    [Fact]
    public void RefusesAnOrderThatIsNotOneOfReadOrder()
    {
        var exception = Assert.Throws<ArgumentException>(new ReadOptions { Order = (ReadOrder)5 }.Check);

        Assert.Equal("The read options have an order that is neither OldestFirst nor NewestFirst, but 5.", exception.Message);
    }

    [Fact]
    public void ReadsOldestFirstWithoutBoundsByDefault()
    {
        var options = new ReadOptions();

        Assert.Null(options.LowerBound);
        Assert.Null(options.UpperBound);
        Assert.Equal(ReadOrder.OldestFirst, options.Order);
    }

    // A bound names itself the way it is written in the code, so that a message can name it.
    [Fact]
    public void NamesABoundTheWayItIsWritten()
    {
        Assert.Equal("FromEvent('3')", LowerBound.FromEvent("3").ToString());
        Assert.Equal("AfterEvent('3')", LowerBound.AfterEvent("3").ToString());
        Assert.Equal("UpToEvent('3')", UpperBound.UpToEvent("3").ToString());
        Assert.Equal("BeforeEvent('3')", UpperBound.BeforeEvent("3").ToString());
        Assert.Equal($"FromLatestEvent('/books/42', '{EventType}')", _fromLatest.ToString());
    }

    // Bounds and options are values, so that two of them that describe the same read can be
    // compared, for example in a test.
    [Fact]
    public void ComparesBoundsAndOptionsByWhatTheyDescribe()
    {
        Assert.Equal(LowerBound.FromEvent("3"), LowerBound.FromEvent("3"));
        Assert.NotEqual(LowerBound.FromEvent("3"), LowerBound.AfterEvent("3"));
        Assert.NotEqual(UpperBound.UpToEvent("3"), UpperBound.BeforeEvent("3"));
        Assert.NotEqual(
            LowerBound.FromLatestEvent("/books/42", EventType, IfLatestEventIsMissing.ReadEverything),
            LowerBound.FromLatestEvent("/books/42", EventType, IfLatestEventIsMissing.ReadNothing));
        Assert.Equal(
            new ReadOptions { LowerBound = LowerBound.AfterEvent("3"), Order = ReadOrder.NewestFirst },
            new ReadOptions { LowerBound = LowerBound.AfterEvent("3"), Order = ReadOrder.NewestFirst });
    }

    [Fact]
    public void RefusesASubjectForTheLatestEventThatDoesNotStartWithASlash()
    {
        var exception = Assert.Throws<ArgumentException>(() => LowerBound.FromLatestEvent("books/42", EventType, IfLatestEventIsMissing.ReadEverything));

        Assert.Equal("subject", exception.ParamName);
        Assert.Equal(new ArgumentException("The subject 'books/42' must start with a slash.", "subject").Message, exception.Message);
    }

    [Fact]
    public void RefusesWhatToDoIfTheLatestEventIsMissingThatIsNotOneOfIfLatestEventIsMissing()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => LowerBound.FromLatestEvent("/books/42", EventType, (IfLatestEventIsMissing)7));

        Assert.Equal("ifMissing", exception.ParamName);
        Assert.StartsWith("FromLatestEvent needs ReadEverything or ReadNothing, not 7.", exception.Message, StringComparison.Ordinal);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => LowerBound.FromEvent(null!));
        Assert.Throws<ArgumentNullException>(() => LowerBound.AfterEvent(null!));
        Assert.Throws<ArgumentNullException>(() => UpperBound.UpToEvent(null!));
        Assert.Throws<ArgumentNullException>(() => UpperBound.BeforeEvent(null!));
        Assert.Throws<ArgumentNullException>(() => LowerBound.FromLatestEvent(null!, EventType, IfLatestEventIsMissing.ReadEverything));
        Assert.Throws<ArgumentNullException>(() => LowerBound.FromLatestEvent("/books/42", null!, IfLatestEventIsMissing.ReadEverything));
    }

    // An empty range is no mistake of the code, nor a failure of the database: the caller asked
    // for a range in which no event can lie.
    [Fact]
    public void RefusesAnEmptyRangeWithAnExceptionOfNoCategory()
    {
        Exception exception = Assert.Throws<EmptyRangeException>(new ReadOptions { UpperBound = UpperBound.BeforeEvent("0") }.Check);

        Assert.Equal(typeof(Exception), typeof(EmptyRangeException).BaseType);
        Assert.False(exception is DomainException or TransientException or PermanentException);
    }

    private static void AssertEmpty(ReadOptions options, string range)
    {
        var exception = Assert.Throws<EmptyRangeException>(options.Check);

        Assert.Equal($"The range is empty, since no event can lie {range}.", exception.Message);
    }

    private static void AssertNotARevision(ReadOptions options, string eventId)
    {
        var exception = Assert.Throws<NotARevisionException>(options.Check);

        Assert.Equal(eventId, exception.Revision);
    }
}
