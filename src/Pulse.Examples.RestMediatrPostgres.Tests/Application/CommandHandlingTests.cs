using FluentAssertions;
using MediatR;
using Pulse.Examples.RestMediatrPostgres.Domain.WriteModel.Books.Commands;
using Pulse.Examples.RestMediatrPostgres.Tests.TestSetup;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Examples.RestMediatrPostgres.Tests.Application;

public class CommandHandlingTests(
    ITestOutputHelper testOutputHelper,
    ApplicationFixture fixture
) : TestBed<ApplicationFixture>(testOutputHelper, fixture)
{
    [Fact]
    public async Task RegisterBookCommandHandling()
    {
        var mediator = fixture.Get<IMediator>(testOutputHelper);
        var command = new RegisterBookCommand(
            "Test Book",
            "Test Author"
        );
        var bookId = await mediator.Send(command, TestContext.Current.CancellationToken);

        bookId.Should().NotBeEmpty();
    }
}
