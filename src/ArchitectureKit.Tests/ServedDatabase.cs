using System;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using EventSourcingDb;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace ArchitectureKit.Tests;

// Serves a FakeDatabase on Kestrel, for what only a real connection shows, which the FakeDatabase
// as the handler of the HttpClient cannot: a redirect that the HttpClient follows, a connection
// that breaks while the request is still being sent, or an answer that never arrives. A request
// that answerOnTheConnection does not answer itself, which it tells by returning false, goes to
// the FakeDatabase as it arrived.
public static class ServedDatabase
{
    public static Task<WebApplication> StartAsync(FakeDatabase fakeDatabase, Func<HttpContext, Task<bool>>? answerOnTheConnection = null)
    {
        return TestApplication.StartOnKestrelAsync(application => application.Run(async context =>
        {
            if (answerOnTheConnection is not null && await answerOnTheConnection(context))
            {
                return;
            }

            await ForwardAsync(fakeDatabase, context);
        }));
    }

    // A client as an application creates it from an address, whose HttpClient follows redirects,
    // unlike one that is handed a FakeDatabase as its handler.
    public static IClient CreateClient(WebApplication application, ClientOptions? options = null)
    {
        return new Client(new Uri(application.Urls.First()), "secret", options ?? new ClientOptions());
    }

    private static async Task ForwardAsync(FakeDatabase fakeDatabase, HttpContext context)
    {
        using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), new Uri($"http://eventsourcingdb.test{context.Request.Path}"));
        // The database is asked with GET for nothing that has a body, and with POST for everything
        // else, whose body may arrive in chunks, without a length.
        if (HttpMethods.IsPost(context.Request.Method))
        {
            request.Content = new StreamContent(context.Request.Body);
        }

        // The FakeDatabase answers every request of a test, so the invoker must not dispose it.
        using var invoker = new HttpMessageInvoker(fakeDatabase, disposeHandler: false);
        using var response = await invoker.SendAsync(request, context.RequestAborted);

        context.Response.StatusCode = (int)response.StatusCode;
        foreach (var header in response.Headers.Concat(response.Content.Headers))
        {
            context.Response.Headers[header.Key] = header.Value.ToArray();
        }

        await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
    }
}
