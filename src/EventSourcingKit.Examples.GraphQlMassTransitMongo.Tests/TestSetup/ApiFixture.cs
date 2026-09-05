using System;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;
using Xunit.Sdk;
using Xunit.v3;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Tests.TestSetup;

public class ApiFixture : TestBedFixture, IAsyncLifetime
{
    private readonly IMessageSink _messageSink;
    private WebApplicationFactory<global::EventSourcingKit.Examples.GraphQlMassTransitMongo.Program> Factory { get; } = new();
    public HttpClient Client { get; }

    public ApiFixture(IMessageSink messageSink)
    {
        _messageSink = messageSink;

        Client = Factory.CreateClient();
    }

    public T Get<T>(ITestOutputHelper testOutputHelper)
        => GetService<T>(testOutputHelper) ?? throw new Exception($"Service missing: {typeof(T).Name}.");

    public Task WaitForProjections() => Task.Delay(500);

    protected override ValueTask InitializeAsyncCore()
    {
        _messageSink.OnMessage(new DiagnosticMessage("Initializing ApiFixture"));

        return ValueTask.CompletedTask;
    }

    protected override void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IHttpClientFactory>(_ => new WebApplicationHttpClientFactory<global::EventSourcingKit.Examples.GraphQlMassTransitMongo.Program>(Factory));
        services.AddGraphQlClient();
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        await Factory.DisposeAsync();
    }
}

public class WebApplicationHttpClientFactory<T>(
    WebApplicationFactory<T> appFactory
) : IHttpClientFactory where T : class
{
    public HttpClient CreateClient(string name)
    {
        var client = appFactory.CreateClient();
        client.BaseAddress = new Uri(client.BaseAddress!, "graphql");

        return client;
    }
}
