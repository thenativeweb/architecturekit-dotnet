using Xunit;

namespace ArchitectureKit.Tests;

public class DomainExceptionTests
{
    [Fact]
    public void CarriesItsMessageExactlyAsGiven()
    {
        var limit = 10;

        var exception = new DomainException($"The limit of {limit} would be exceeded.");

        Assert.Equal("The limit of 10 would be exceeded.", exception.Message);
    }

    [Fact]
    public void DescribesAViolatedRuleWithoutAMessageOfItsOwn()
    {
        var exception = new DomainException();

        Assert.Equal("A domain rule was violated.", exception.Message);
    }
}
