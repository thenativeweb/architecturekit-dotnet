using System.Threading.Tasks;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.WriteModel.Books.Commands;
using EventSourcingKit.Examples.RestMediatrPostgres.Tests.TestSetup;
using FluentAssertions;
using MediatR;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Tests.Domain;

public class CommandHandlingTests(
    ITestOutputHelper testOutputHelper,
    ApplicationFixture fixture
) : TestBed<ApplicationFixture>(testOutputHelper, fixture)
{
    [Fact]
    public async Task RegisterBookCommandHandling()
    {
        var mediator = _fixture.Get<IMediator>(_testOutputHelper);
        var command = new RegisterBookCommand(
            "Test Book",
            "Test Author"
        );
        var bookId = await mediator.Send(command, TestContext.Current.CancellationToken);

        bookId.Should().NotBeEmpty();
    }
}
