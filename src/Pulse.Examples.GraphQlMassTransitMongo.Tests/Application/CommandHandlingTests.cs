using FluentAssertions;
using MassTransit;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.CommandHandlers;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Commands;
using Pulse.Examples.GraphQlMassTransitMongo.Tests.TestSetup;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Examples.GraphQlMassTransitMongo.Tests.Application;

public class CommandHandlingTests(
    ITestOutputHelper testOutputHelper,
    ApplicationFixture fixture
) : TestBed<ApplicationFixture>(testOutputHelper, fixture)
{
    [Fact]
    public async Task RegisterBookCommandHandling()
    {
        var client = _fixture.Get<IRequestClient<RegisterBookCommand>>(testOutputHelper);
        var command = new RegisterBookCommand(
            "Test Book",
            "Test Author"
        );
        var response = await client.GetResponse<RegisterBookCommandResult>(
            command, TestContext.Current.CancellationToken
        );

        response.Message.BookId.Should().NotBeEmpty();
    }
}
