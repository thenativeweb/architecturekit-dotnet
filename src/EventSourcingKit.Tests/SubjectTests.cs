using System;
using FluentAssertions;
using Xunit;

namespace EventSourcingKit.Tests;

public class SubjectTests
{
    [Fact]
    public void ThrowsWhenSubjectDoesNotStartWithSlash()
    {
        var createSubject = () => new Subject("books/123");
        createSubject.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("/books/123", "/books/123", true)]
    public void SubjectPrependPrefix(string subjectString, string otherSubjectString, bool isEqual)
    {
        var subject = Subject.Parse(subjectString);
        var otherSubject = Subject.Parse(otherSubjectString);

        subject.Equals(otherSubject).Should().Be(isEqual);
    }
}
