using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using EventSourcingDb;
using Xunit;
using DatabasePrecondition = EventSourcingDb.Types.Precondition;

namespace ArchitectureKit.Tests;

// Which of the declared preconditions the database names as the one that did not hold. A database
// that offers the v2 API names its index among those of the write, which is its index among the
// declared ones, since the store keeps their order (see PreconditionResolutionTests).
public class ViolatedPreconditionTests
{
    private static readonly IReadOnlyList<Precondition> _declared =
    [
        Precondition.OnStateRead(),
        Precondition.OnEventId("/books/42", "1"),
        Precondition.OnEventId("/books/43", "1"),
        Precondition.OnPristineSubject("/books/44"),
        Precondition.Require(DatabasePrecondition.IsEventQlQueryTruePrecondition("FROM e IN events PROJECT INTO COUNT() == 0")),
    ];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void IsTheDeclaredPreconditionAtTheIndexTheDetailsName(int index)
    {
        Assert.Same(_declared[index], Precondition.Violated(Violation($$"""{"precondition":{{index}}}"""), _declared));
    }

    // A revision of the caller on the subject of the command checks the same as OnStateRead filled
    // in, so only the index tells them apart.
    [Fact]
    public void TellsTheStateReadFromTheOthersOfTheSameKindOnItsOwnSubjectAndOnAnotherOne()
    {
        Assert.True(Precondition.Violated(Violation("""{"precondition":0}"""), _declared)?.IsOnStateRead);
        Assert.False(Precondition.Violated(Violation("""{"precondition":1}"""), _declared)?.IsOnStateRead);
        Assert.False(Precondition.Violated(Violation("""{"precondition":2}"""), _declared)?.IsOnStateRead);
    }

    [Theory]
    [InlineData("""{"precondition":5}""")]
    [InlineData("""{"precondition":-1}""")]
    [InlineData("""{"precondition":1099511627776}""")]
    public void IsNoneForAnIndexBeyondTheDeclaredPreconditions(string details)
    {
        Assert.Null(Precondition.Violated(Violation(details), _declared));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"precondition":null}""")]
    [InlineData("""{"index":1}""")]
    public void IsNoneForDetailsWithoutAnIndex(string? details)
    {
        Assert.Null(Precondition.Violated(Violation(details), _declared));
    }

    [Theory]
    [InlineData("\"1\"")]
    [InlineData("1.5")]
    [InlineData("true")]
    [InlineData("[1]")]
    [InlineData("1")]
    [InlineData("""{"precondition":"1"}""")]
    [InlineData("""{"precondition":1.5}""")]
    public void IsNoneForDetailsThatCannotBeRead(string details)
    {
        Assert.Null(Precondition.Violated(Violation(details), _declared));
    }

    [Fact]
    public void IsNoneForADatabaseThatOffersJustTheV1ApiWhichNamesNone()
    {
        Assert.Null(Precondition.Violated(new DbApiException(HttpStatusCode.Conflict, "state conflict"), _declared));
    }

    [Fact]
    public void IsNoneForAnotherCodeEvenIfItsDetailsNameAPrecondition()
    {
        var answer = new DbApiException(HttpStatusCode.OK, "refused", ErrorCodes.EventSchemaViolated, JsonDocument.Parse("""{"precondition":0}""").RootElement);

        Assert.Null(Precondition.Violated(answer, _declared));
    }

    [Fact]
    public void IsNoneForAFailureWithoutAnAnswer()
    {
        Assert.Null(Precondition.Violated(new HttpRequestException("Connection refused."), _declared));
    }

    [Fact]
    public void FindsTheAnswerOfTheDatabaseWithinTheConflictOfTheStore()
    {
        var conflict = DatabaseFailures.Classify(Violation("""{"precondition":3}"""), "writing to the subject '/books/42'");

        Assert.Same(_declared[3], Precondition.Violated(conflict, _declared));
    }

    private static DbApiException Violation(string? details)
    {
        return new DbApiException(
            HttpStatusCode.OK,
            "a precondition did not hold",
            ErrorCodes.PreconditionViolated,
            details is null ? null : JsonDocument.Parse(details).RootElement);
    }
}
