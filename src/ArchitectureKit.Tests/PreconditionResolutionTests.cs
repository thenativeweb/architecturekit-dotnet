using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Xunit;
using DatabasePrecondition = EventSourcingDb.Types.Precondition;

namespace ArchitectureKit.Tests;

// How the store turns the preconditions a command declares into the ones the database checks.
public class PreconditionResolutionTests
{
    [Fact]
    public void FillsInTheStateReadWithTheLastEventRead()
    {
        var resolved = Precondition.Resolve("/books/42", [Precondition.OnStateRead()], "7");

        Assert.Equal([Json(DatabasePrecondition.IsSubjectOnEventIdPrecondition("/books/42", "7"))], resolved.Select(Json));
    }

    [Fact]
    public void FillsInTheStateReadOnASubjectWithoutEventsWithAPristineCheck()
    {
        var resolved = Precondition.Resolve("/books/42", [Precondition.OnStateRead()], null);

        Assert.Equal([Json(DatabasePrecondition.IsSubjectPristinePrecondition("/books/42"))], resolved.Select(Json));
    }

    [Fact]
    public void PassesRequiredPreconditionsOnAsTheyAreInOrder()
    {
        var pristine = DatabasePrecondition.IsSubjectPristinePrecondition("/books/43");
        var query = DatabasePrecondition.IsEventQlQueryTruePrecondition("FROM e IN events PROJECT INTO COUNT() == 0");

        var resolved = Precondition.Resolve("/books/42", [Precondition.Require(pristine), Precondition.Require(query)], "7");

        Assert.Equal([pristine, query], resolved);
    }

    [Fact]
    public void TurnsAnEventIdIntoTheRevisionCheckOfTheDatabase()
    {
        var resolved = Precondition.Resolve("/books/42", [Precondition.OnEventId("/books/43", "3")], "7");

        Assert.Equal([Json(DatabasePrecondition.IsSubjectOnEventIdPrecondition("/books/43", "3"))], resolved.Select(Json));
    }

    [Fact]
    public void ChecksNothingForUnconditionally()
    {
        Assert.Empty(Precondition.Resolve("/books/42", [Precondition.Unconditionally()], "7"));
    }

    // The database names a precondition that did not hold by its index, which has to be the index
    // of the declared one.
    [Fact]
    public void ResolvesEveryDeclaredPreconditionAtTheIndexItIsDeclaredAtAddingNone()
    {
        var query = DatabasePrecondition.IsEventQlQueryTruePrecondition("FROM e IN events PROJECT INTO COUNT() == 0");
        IReadOnlyList<Precondition> declared =
        [
            Precondition.OnPopulatedSubject("/books/1"),
            Precondition.OnStateRead(),
            Precondition.OnEventId("/books/2", "5"),
            Precondition.OnPristineSubject("/books/3"),
            Precondition.Require(query),
        ];

        var resolved = Precondition.Resolve("/books/42", declared, "7");

        Assert.Equal(declared.Count, resolved.Count);
        Assert.Equal(Json(DatabasePrecondition.IsSubjectPopulatedPrecondition("/books/1")), Json(resolved[0]));
        Assert.Equal(Json(DatabasePrecondition.IsSubjectOnEventIdPrecondition("/books/42", "7")), Json(resolved[1]));
        Assert.Equal(Json(DatabasePrecondition.IsSubjectOnEventIdPrecondition("/books/2", "5")), Json(resolved[2]));
        Assert.Equal(Json(DatabasePrecondition.IsSubjectPristinePrecondition("/books/3")), Json(resolved[3]));
        Assert.Same(query, resolved[4]);
    }

    // The preconditions of the client are records whose payloads compare by reference, so they are
    // compared by what is sent to the database.
    private static string Json(DatabasePrecondition precondition) => JsonSerializer.Serialize(precondition);
}
