using System;
using System.Linq;
using System.Text.Json;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class RevisionTests
{
    [Theory]
    [InlineData("0", 0UL)]
    [InlineData("7", 7UL)]
    [InlineData("10", 10UL)]
    [InlineData("002", 2UL)]
    [InlineData("9223372036854775807", 9223372036854775807UL)]
    public void ReturnsTheNumberOfARevision(string revision, ulong number)
    {
        Assert.Equal(number, Revision.Parse(revision));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("-1")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    [InlineData("0x10")]
    [InlineData("+1")]
    [InlineData("1_000")]
    [InlineData("١")]
    [InlineData("9223372036854775808")]
    [InlineData("18446744073709551615")]
    [InlineData("99999999999999999999")]
    public void RefusesWhatIsNotARevisionNamingTheValue(string revision)
    {
        var exception = Assert.Throws<NotARevisionException>(() => Revision.Parse(revision));

        Assert.Equal(revision, exception.Revision);
        Assert.Equal($"The value '{revision}' is not a revision, since a revision is a decimal number from 0 to 9223372036854775807.", exception.Message);
        Assert.Null(exception.InnerException);
    }

    // A message may end up in a log, so what it quotes cannot start a line of its own, while the
    // exception keeps the value as it is.
    [Fact]
    public void QuotesControlCharactersInTheMessage()
    {
        var exception = Assert.Throws<NotARevisionException>(() => Revision.Parse("1\n"));

        Assert.Equal("1\n", exception.Revision);
        Assert.Equal("The value '1\\n' is not a revision, since a revision is a decimal number from 0 to 9223372036854775807.", exception.Message);
    }

    // A value that is not a revision usually comes from the caller, so it belongs to no category,
    // and it is the exception that .NET throws for a value that cannot be parsed.
    [Fact]
    public void RefusesWithAFormatExceptionOfNoCategory()
    {
        Exception exception = Assert.Throws<NotARevisionException>(() => Revision.Parse("abc"));

        Assert.IsAssignableFrom<FormatException>(exception);
        Assert.False(exception is DomainException or TransientException or PermanentException);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => Revision.Parse(null!));
    }

    // The trap this exists for: as text, "10" sorts before "9". No revision, which a view has
    // before it has seen anything, comes before every revision, including "0", which is the ID of
    // the first event.
    [Theory]
    [InlineData(null, null, 0)]
    [InlineData("0", "0", 0)]
    [InlineData("7", "7", 0)]
    [InlineData(null, "0", -1)]
    [InlineData("0", null, 1)]
    [InlineData("1", "2", -1)]
    [InlineData("2", "1", 1)]
    [InlineData("9", "10", -1)]
    [InlineData("10", "9", 1)]
    [InlineData("100", "99", 1)]
    [InlineData("9223372036854775807", "9223372036854775806", 1)]
    [InlineData("002", "2", 0)]
    public void ComparesRevisionsAsNumbers(string? left, string? right, int comparison)
    {
        Assert.Equal(comparison, Math.Sign(Revision.Compare(left, right)));
    }

    // The empty string is the ID of no event, unlike null, which stands for no revision.
    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("-1")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    [InlineData("0x10")]
    [InlineData("+1")]
    [InlineData("9223372036854775808")]
    [InlineData("18446744073709551615")]
    [InlineData("99999999999999999999")]
    public void RefusesToCompareWhatIsNotARevisionOnEitherSide(string revision)
    {
        Assert.Equal(revision, Assert.Throws<NotARevisionException>(() => Revision.Compare(revision, "1")).Revision);
        Assert.Equal(revision, Assert.Throws<NotARevisionException>(() => Revision.Compare("1", revision)).Revision);

        // Both sides are read before either is compared, so a value that is no revision is refused
        // even next to no revision at all.
        Assert.Throws<NotARevisionException>(() => Revision.Compare(revision, null));
        Assert.Throws<NotARevisionException>(() => Revision.Compare(null, revision));
    }

    // Comparing reads both sides by the rules of Parse, so that the two never disagree on what a
    // revision is.
    [Theory]
    [InlineData("0")]
    [InlineData("007")]
    [InlineData("9223372036854775807")]
    [InlineData("")]
    [InlineData("1_000")]
    [InlineData("١")]
    [InlineData("１")]
    [InlineData("9223372036854775808")]
    public void ReadsARevisionByTheRulesOfParse(string revision)
    {
        var isRevision = Record.Exception(() => Revision.Parse(revision)) is null;

        Assert.Equal(isRevision, Record.Exception(() => Revision.Compare(revision, "0")) is null);
        Assert.Equal(isRevision, Record.Exception(() => Revision.Compare("0", revision)) is null);
    }

    // Every pair, so that comparing agrees with parsing on what a revision is and on the order of
    // the numbers, also where the text of two revisions orders otherwise, as for "002" and "10".
    [Fact]
    public void ComparesExactlyWhatParseReadsInTheOrderOfTheNumbers()
    {
        string[] values =
        [
            "0", "1", "2", "002", "9", "10", "99", "100", "9223372036854775806", "9223372036854775807",
            "", "abc", "1.5", "-1", " 1", "1 ", "0x10", "+1", "1_000", "\u0661", "\uFF11", "9223372036854775808", "18446744073709551615", "99999999999999999999",
        ];

        foreach (var left in values)
        {
            foreach (var right in values)
            {
                var hasLeft = TryParseWithParse(left, out var leftNumber);
                var hasRight = TryParseWithParse(right, out var rightNumber);

                if (!hasLeft || !hasRight)
                {
                    Assert.Throws<NotARevisionException>(() => Revision.Compare(left, right));

                    continue;
                }

                Assert.Equal(Math.Sign(leftNumber.CompareTo(rightNumber)), Math.Sign(Revision.Compare(left, right)));
            }
        }
    }

    // The order of the events is not assumed, numbers decide rather than text, and an ID that is
    // no revision, which the database never hands out, is left out rather than failing.
    [Theory]
    [InlineData(new string[0], null)]
    [InlineData(new[] { "7" }, "7")]
    [InlineData(new[] { "7", "8" }, "8")]
    [InlineData(new[] { "10", "9" }, "10")]
    [InlineData(new[] { "x", "3" }, "3")]
    [InlineData(new[] { "x" }, null)]
    public void TakesTheHighestEventIdOfAWriteForItsRevision(string[] eventIds, string? revision)
    {
        Assert.Equal(revision, Revision.Of(eventIds.Select(EventWithId)));
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNullForTheEventsOfAWrite()
    {
        Assert.Throws<ArgumentNullException>(() => Revision.Of(null!));
    }

    // Reads the value with Parse, the rule that callers see, rather than with the internal TryParse,
    // which Compare reads with, so that Compare is not checked against itself.
    private static bool TryParseWithParse(string value, out ulong number)
    {
        try
        {
            number = Revision.Parse(value);

            return true;
        }
        catch (NotARevisionException)
        {
            number = 0;

            return false;
        }
    }

    private static Event EventWithId(string eventId) =>
        EventSourcingDbModelFactory.Event(
            id: eventId,
            time: DateTimeOffset.UnixEpoch,
            source: "https://architecturekit.test",
            subject: "/books/42",
            type: "io.architecturekit.test.revision.book-added",
            data: JsonSerializer.SerializeToElement(new { }));
}
