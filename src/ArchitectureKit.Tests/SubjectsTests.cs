using System;
using Xunit;

namespace ArchitectureKit.Tests;

public class SubjectsTests
{
    [Fact]
    public void NamesASubjectWithTheSubjectsBelowIt()
    {
        var subjects = Subjects.Tree("/books");

        Assert.Equal("/books", subjects.Subject);
        Assert.True(subjects.IsTree);
    }

    [Fact]
    public void NamesASubjectAlone()
    {
        var subjects = Subjects.Exact("/books/42");

        Assert.Equal("/books/42", subjects.Subject);
        Assert.False(subjects.IsTree);
    }

    [Fact]
    public void TakesTheRootForAllSubjects()
    {
        Assert.Equal("/", Subjects.Tree("/").Subject);
    }

    // Subjects are values, so that two of them that name the same read can be compared, for
    // example in a test, while a tree and an exact subject are different reads.
    [Fact]
    public void ComparesByWhatItNames()
    {
        Assert.Equal(Subjects.Tree("/books"), Subjects.Tree("/books"));
        Assert.NotEqual(Subjects.Tree("/books"), Subjects.Exact("/books"));
        Assert.NotEqual(Subjects.Tree("/books"), Subjects.Tree("/readers"));
    }

    [Theory]
    [InlineData("books")]
    [InlineData("")]
    [InlineData(" /books")]
    public void RefusesASubjectThatDoesNotStartWithASlash(string subject)
    {
        AssertRefused(() => Subjects.Tree(subject), $"The subject '{subject}' must start with a slash.");
        AssertRefused(() => Subjects.Exact(subject), $"The subject '{subject}' must start with a slash.");
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => Subjects.Tree(null!));
        Assert.Throws<ArgumentNullException>(() => Subjects.Exact(null!));
    }

    private static void AssertRefused(Action action, string message)
    {
        var exception = Assert.Throws<ArgumentException>(action);

        Assert.Equal("subject", exception.ParamName);
        Assert.Equal(new ArgumentException(message, "subject").Message, exception.Message);
    }
}
