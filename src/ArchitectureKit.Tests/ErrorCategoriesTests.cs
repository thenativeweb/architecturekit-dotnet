using System;
using Xunit;

namespace ArchitectureKit.Tests;

public class ErrorCategoriesTests
{
    [Fact]
    public void SortsAConflictUnderTheTransientFailures()
    {
        Exception conflict = new ConflictException();

        Assert.IsAssignableFrom<TransientException>(conflict);
        Assert.False(conflict is PermanentException);
    }

    [Fact]
    public void SortsAnUnverifiedEventUnderThePermanentFailuresSoThatItIsNotRetried()
    {
        Exception unverified = new UnverifiedException();

        Assert.IsAssignableFrom<PermanentException>(unverified);
        Assert.False(unverified is TransientException);
    }

    [Fact]
    public void KeepsTheCategoriesApart()
    {
        Exception domain = new DomainException("A rule applies.");
        Exception transient = new TransientException();
        Exception permanent = new PermanentException();

        Assert.False(domain is TransientException || domain is PermanentException);
        Assert.False(transient is DomainException || transient is PermanentException);
        Assert.False(permanent is DomainException || permanent is TransientException);
    }

    // Neither trying again nor giving up is right for a write whose events may have been stored, so
    // it belongs to no category, and a caller has to find out what happened.
    [Fact]
    public void SortsAnUnknownOutcomeIntoNoCategory()
    {
        Exception outcomeUnknown = new OutcomeUnknownException();

        Assert.False(outcomeUnknown is DomainException || outcomeUnknown is TransientException || outcomeUnknown is PermanentException);
    }

    // A failure that is written for the caller may reach them with its text, so the text names
    // what is wrong rather than the library it comes from.
    [Theory]
    [InlineData(typeof(TransientException), "A transient failure occurred.")]
    [InlineData(typeof(PermanentException), "A permanent failure occurred.")]
    [InlineData(typeof(ConflictException), "A precondition did not hold.")]
    [InlineData(typeof(UnverifiedException), "An event could not be verified.")]
    [InlineData(typeof(OutcomeUnknownException), "The outcome of a write is unknown, since its events may have been stored.")]
    public void DescribesEachCategoryWithoutAMessageOfItsOwn(Type category, string text)
    {
        var exception = Activator.CreateInstance(category);

        Assert.Equal(text, Assert.IsAssignableFrom<Exception>(exception).Message);
    }

    [Fact]
    public void KeepsTheMessageAndTheCauseItIsGiven()
    {
        var cause = new InvalidOperationException("The cause.");

        var exceptions = new Exception[]
        {
            new DomainException("The message.", cause),
            new TransientException("The message.", cause),
            new ConflictException("The message.", cause),
            new PermanentException("The message.", cause),
            new UnverifiedException("The message.", cause),
            new OutcomeUnknownException("The message.", cause),
        };

        foreach (var exception in exceptions)
        {
            Assert.Equal("The message.", exception.Message);
            Assert.Same(cause, exception.InnerException);
        }
    }

    [Fact]
    public void SortsAnExceptionOfTheApplicationIntoACategoryByDerivingFromIt()
    {
        Exception exception = new BookAlreadyBorrowedException();

        Assert.IsAssignableFrom<DomainException>(exception);
        Assert.Equal("The book is already borrowed.", exception.Message);
    }

    private sealed class BookAlreadyBorrowedException() : DomainException("The book is already borrowed.");
}
