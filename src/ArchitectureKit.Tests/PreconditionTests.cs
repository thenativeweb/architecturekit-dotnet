using System;
using System.Collections.Generic;
using EventSourcingDb.Types;
using Xunit;
using DatabasePrecondition = EventSourcingDb.Types.Precondition;

namespace ArchitectureKit.Tests;

public class PreconditionTests
{
    private const string Command = "ArchitectureKit.Tests.PreconditionTests.BorrowBook";

    [Fact]
    public void TellsHowItWasMade()
    {
        var pristine = DatabasePrecondition.IsSubjectPristinePrecondition("/books/42");

        var required = Precondition.Require(pristine);
        Assert.Equal(pristine, required.Database);
        Assert.False(required.IsOnStateRead);
        Assert.False(required.IsUnconditional);

        Assert.Null(Precondition.OnStateRead().Database);
        Assert.True(Precondition.OnStateRead().IsOnStateRead);
        Assert.False(Precondition.OnStateRead().IsUnconditional);

        Assert.Null(Precondition.Unconditionally().Database);
        Assert.False(Precondition.Unconditionally().IsOnStateRead);
        Assert.True(Precondition.Unconditionally().IsUnconditional);
    }

    [Fact]
    public void MakesTheSubjectPreconditionsFromThoseOfTheClient()
    {
        var pristine = Precondition.OnPristineSubject("/books/42");
        Assert.Equal(Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition("/books/42")), pristine);
        Assert.Equal(DatabasePrecondition.IsSubjectPristinePrecondition("/books/42"), pristine.Database);
        Assert.False(pristine.IsOnStateRead || pristine.IsUnconditional);

        var populated = Precondition.OnPopulatedSubject("/books/42");
        Assert.Equal(Precondition.Require(DatabasePrecondition.IsSubjectPopulatedPrecondition("/books/42")), populated);
        Assert.Equal(DatabasePrecondition.IsSubjectPopulatedPrecondition("/books/42"), populated.Database);
        Assert.False(populated.IsOnStateRead || populated.IsUnconditional);
    }

    // The ID of OnEventId is checked before anything is read, while Require leaves it to the
    // database, so the two are told apart, although the database checks the same for them.
    [Fact]
    public void StandsForTheRevisionCheckOfTheClientButIsAKindOfItsOwn()
    {
        var made = Precondition.OnEventId("/books/42", "7");

        Assert.Equal(DatabasePrecondition.IsSubjectOnEventIdPrecondition("/books/42", "7"), made.Database);
        Assert.NotEqual(Precondition.Require(DatabasePrecondition.IsSubjectOnEventIdPrecondition("/books/42", "7")), made);
        Assert.False(made.IsOnStateRead || made.IsUnconditional);
    }

    [Fact]
    public void GuardsTheSubjectItNames()
    {
        Assert.NotEqual(Precondition.OnPristineSubject("/books/23"), Precondition.OnPristineSubject("/books/42"));
        Assert.NotEqual(Precondition.OnPopulatedSubject("/books/23"), Precondition.OnPopulatedSubject("/books/42"));
        Assert.NotEqual(Precondition.OnEventId("/books/23", "7"), Precondition.OnEventId("/books/42", "7"));
        Assert.NotEqual(Precondition.OnEventId("/books/42", "6"), Precondition.OnEventId("/books/42", "7"));
        Assert.NotEqual(Precondition.OnPristineSubject("/books/42"), Precondition.OnPopulatedSubject("/books/42"));
    }

    [Fact]
    public void EqualsAPreconditionOfTheSameKindThatChecksTheSame()
    {
        AssertEqual(Precondition.OnStateRead(), Precondition.OnStateRead());
        AssertEqual(Precondition.Unconditionally(), Precondition.Unconditionally());
        AssertEqual(Precondition.OnEventId("/books/42", "7"), Precondition.OnEventId("/books/42", "7"));
        AssertEqual(
            Precondition.Require(DatabasePrecondition.IsEventQlQueryTruePrecondition("FROM e IN events PROJECT INTO COUNT() == 0")),
            Precondition.Require(DatabasePrecondition.IsEventQlQueryTruePrecondition("FROM e IN events PROJECT INTO COUNT() == 0")));

        Assert.NotEqual(Precondition.OnStateRead(), Precondition.Unconditionally());
        Assert.NotEqual(
            Precondition.Require(DatabasePrecondition.IsEventQlQueryTruePrecondition("FROM e IN events PROJECT INTO COUNT() == 0")),
            Precondition.Require(DatabasePrecondition.IsEventQlQueryTruePrecondition("FROM e IN events PROJECT INTO COUNT() == 1")));
    }

    [Fact]
    public void TellsTheKindsOfTheKitApart()
    {
        Precondition[] kinds =
        [
            Precondition.OnStateRead(),
            Precondition.Unconditionally(),
            Precondition.OnPristineSubject("/books/42"),
            Precondition.OnEventId("/books/42", "7"),
        ];

        for (var left = 0; left < kinds.Length; left++)
        {
            for (var right = 0; right < kinds.Length; right++)
            {
                Assert.Equal(left == right, kinds[left].Equals(kinds[right]));
            }
        }
    }

    // Options that leave a check to the subject alone are what no options mean to the database.
    [Fact]
    public void TakesOptionsThatChangeNothingForNone()
    {
        var unchanged = new PreconditionOptions(Recursive: false);
        var recursive = new PreconditionOptions(Recursive: true);

        AssertEqual(
            Precondition.OnPristineSubject("/books/42"),
            Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition("/books/42", unchanged)));
        AssertEqual(
            Precondition.OnPopulatedSubject("/books/42"),
            Precondition.Require(DatabasePrecondition.IsSubjectPopulatedPrecondition("/books/42", unchanged)));
        AssertEqual(
            Precondition.Require(DatabasePrecondition.IsSubjectOnEventIdPrecondition("/books/42", "7")),
            Precondition.Require(DatabasePrecondition.IsSubjectOnEventIdPrecondition("/books/42", "7", unchanged)));

        Assert.NotEqual(
            Precondition.OnPristineSubject("/books"),
            Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition("/books", recursive)));
    }

    [Fact]
    public void ShowsItselfAsWhatMadeItWithWhatTheDatabaseChecks()
    {
        Assert.Equal("Precondition.OnStateRead()", Precondition.OnStateRead().ToString());
        Assert.Equal("Precondition.Unconditionally()", Precondition.Unconditionally().ToString());
        Assert.Equal(
            """Precondition.Require({"type":"isSubjectPristine","payload":{"subject":"/books/42"}})""",
            Precondition.OnPristineSubject("/books/42").ToString());
        Assert.Equal(
            """Precondition.OnEventId({"type":"isSubjectOnEventId","payload":{"subject":"/books/42","eventId":"7"}})""",
            Precondition.OnEventId("/books/42", "7").ToString());
        Assert.Equal(
            """Precondition.Require({"type":"isSubjectPopulated","payload":{"subject":"/books","options":{"recursive":true}}})""",
            Precondition.Require(DatabasePrecondition.IsSubjectPopulatedPrecondition("/books", new PreconditionOptions(Recursive: true))).ToString());
    }

    [Fact]
    public void AcceptsTheDeclaredPreconditionsThatCanBeHonored()
    {
        Precondition[][] accepted =
        [
            [Precondition.Unconditionally()],
            [Precondition.OnStateRead()],
            [Precondition.OnPristineSubject("/books/42")],
            [Precondition.OnEventId("/books/42", "0")],
            [Precondition.Require(DatabasePrecondition.IsSubjectPopulatedPrecondition("/books/42")), Precondition.OnStateRead()],
        ];

        foreach (var preconditions in accepted)
        {
            Precondition.Check(new BorrowBook("/books/42", preconditions));
        }
    }

    [Fact]
    public void RefusesACommandThatDeclaresNoPreconditions()
    {
        AssertRefused(
            [],
            $"The command '{Command}' declares no preconditions; use Precondition.Unconditionally() to write without any.");
    }

    // The null-forgiving operator passes what a command can return, although the compiler warns
    // against it.
    [Fact]
    public void TakesNoListOfPreconditionsForNone()
    {
        AssertRefused(
            null!,
            $"The command '{Command}' declares no preconditions; use Precondition.Unconditionally() to write without any.");
    }

    [Fact]
    public void RefusesUnconditionallyTogetherWithOtherPreconditions()
    {
        AssertRefused(
            [Precondition.Unconditionally(), Precondition.OnStateRead()],
            $"The command '{Command}' combines Precondition.Unconditionally() with other preconditions.");
    }

    // The null-forgiving operator passes what a command can return, although the compiler warns
    // against it.
    [Fact]
    public void RefusesAPreconditionThatIsNull()
    {
        AssertRefused(
            [Precondition.OnStateRead(), null!],
            $"The command '{Command}' declares a precondition that is null.");
    }

    // The ID usually comes from the caller, so the exception names neither the command nor the
    // subject, as Revision.Parse does not either.
    [Fact]
    public void RefusesTheFirstIdOfOnEventIdThatIsNotARevision()
    {
        var command = new BorrowBook("/books/42", [
            Precondition.OnEventId("/books/42", "7"),
            Precondition.OnPopulatedSubject("/books/42"),
            Precondition.OnEventId("/books/23", "abc"),
            Precondition.OnEventId("/books/42", "xyz"),
        ]);

        var exception = Assert.Throws<NotARevisionException>(() => Precondition.Check(command));
        Assert.Equal("abc", exception.Revision);
    }

    [Fact]
    public void RefusesAnEmptyIdOfOnEventId()
    {
        var command = new BorrowBook("/books/42", [Precondition.OnEventId("/books/42", "")]);

        var exception = Assert.Throws<NotARevisionException>(() => Precondition.Check(command));
        Assert.Equal("", exception.Revision);
    }

    // A mistake in the code is not hidden behind one of the caller.
    [Fact]
    public void RefusesAMistakeInTheCodeBeforeAnIdThatIsNotARevision()
    {
        AssertRefused(
            [Precondition.OnEventId("/books/42", "abc"), Precondition.Unconditionally()],
            $"The command '{Command}' combines Precondition.Unconditionally() with other preconditions.");
        AssertRefused(
            [Precondition.OnEventId("/books/42", "abc"), null!],
            $"The command '{Command}' declares a precondition that is null.");
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => Precondition.Require(null!));
        Assert.Throws<ArgumentNullException>(() => Precondition.OnPristineSubject(null!));
        Assert.Throws<ArgumentNullException>(() => Precondition.OnPopulatedSubject(null!));
        Assert.Throws<ArgumentNullException>(() => Precondition.OnEventId(null!, "7"));
        Assert.Throws<ArgumentNullException>(() => Precondition.OnEventId("/books/42", null!));
        Assert.Throws<ArgumentNullException>(() => Precondition.Check(null!));
    }

    private static void AssertEqual(Precondition expected, Precondition actual)
    {
        Assert.Equal(expected, actual);
        Assert.Equal(expected.GetHashCode(), actual.GetHashCode());
    }

    private static void AssertRefused(IReadOnlyList<Precondition> preconditions, string message)
    {
        var exception = Assert.Throws<PermanentException>(() => Precondition.Check(new BorrowBook("/books/42", preconditions)));

        Assert.Equal(message, exception.Message);
    }

    private sealed record BorrowBook(string Subject, IReadOnlyList<Precondition> Preconditions) : ICommand;
}
