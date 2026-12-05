using System;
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
}
