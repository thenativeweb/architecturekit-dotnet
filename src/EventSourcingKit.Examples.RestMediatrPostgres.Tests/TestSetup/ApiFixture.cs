using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;
using Xunit.Sdk;
using Xunit.v3;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Tests.TestSetup;

public class ApiFixture : TestBedFixture, IAsyncLifetime
{
    private readonly IMessageSink _messageSink;
    private WebApplicationFactory<Program> Factory { get; } = new();
    public HttpClient Client { get; }

    public ApiFixture(IMessageSink messageSink)
    {
        _messageSink = messageSink;

        Client = Factory.CreateClient();
    }

    public Task WaitForProjections() => Task.Delay(1000);

    protected override ValueTask InitializeAsyncCore()
    {
        _messageSink.OnMessage(new DiagnosticMessage("Initializing ApiFixture"));

        return ValueTask.CompletedTask;
    }

    protected override void AddServices(IServiceCollection services, IConfiguration configuration)
    {
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        await Factory.DisposeAsync();
    }
}
