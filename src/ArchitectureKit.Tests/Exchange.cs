using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;

namespace ArchitectureKit.Tests;

// A request to a handler of an application, built without a server, so that a test controls the
// request in full, such as whether its caller went away, and reads the answer afterwards. It is
// routed to the given pattern, as a request that reaches a handler always is, and is sent to the
// host example.com, as a request of Go's httptest is.
public sealed class Exchange
{
    private readonly ServiceProvider _services;

    public Exchange(string method = "POST", string route = "/notes", Action<IServiceCollection>? configureServices = null)
    {
        var services = new ServiceCollection();
        services.AddFakeLogging();
        configureServices?.Invoke(services);
        _services = services.BuildServiceProvider();

        HttpContext = new DefaultHttpContext { RequestServices = _services };
        HttpContext.Request.Method = method;
        HttpContext.Request.Host = new HostString("example.com");
        HttpContext.Response.Body = new MemoryStream();
        HttpContext.SetEndpoint(new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse(route), order: 0, EndpointMetadataCollection.Empty, route));
    }

    public HttpContext HttpContext { get; }

    // Sends a body, with the given Content-Type, or none if it is null.
    public Exchange WithBody(string? contentType, string body) => WithBody(contentType, new MemoryStream(Encoding.UTF8.GetBytes(body)));

    public Exchange WithBody(string? contentType, Stream body)
    {
        if (contentType is not null)
        {
            HttpContext.Request.ContentType = contentType;
        }

        HttpContext.Request.Body = body;

        return this;
    }

    public Exchange WithHeader(string name, string value)
    {
        HttpContext.Request.Headers[name] = value;

        return this;
    }

    public int Status => HttpContext.Response.StatusCode;

    public string? ContentType => HttpContext.Response.ContentType;

    public string CacheControl => HttpContext.Response.Headers.CacheControl.ToString();

    public string Body => Encoding.UTF8.GetString(((MemoryStream)HttpContext.Response.Body).ToArray());

    // The message of an answer in the format of the kit.
    public string? Message
    {
        get
        {
            using var document = JsonDocument.Parse(Body);

            return document.RootElement.GetProperty("message").GetString();
        }
    }

    public IReadOnlyList<FakeLogRecord> Logs => _services.GetFakeLogCollector().GetSnapshot();
}
