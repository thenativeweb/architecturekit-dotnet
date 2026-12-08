using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ArchitectureKit.Tests;

public class BodyOfTests
{
    public sealed record PreviewRequest
    {
        public string CustomerId { get; init; } = "";

        public int Quantity { get; init; }

        public DeliveryOption? Delivery { get; init; }

        public List<PreviewItem>? Items { get; init; }

        public bool IsGift { get; init; }

        public Dictionary<string, DeliveryOption>? ByWarehouse { get; init; }
    }

    public sealed record DeliveryOption
    {
        public string Address { get; init; } = "";
    }

    public sealed record PreviewItem
    {
        public string BookId { get; init; } = "";
    }

    private static Exchange Posting(string? contentType, string body) => new Exchange().WithBody(contentType, body);

    [Fact]
    public async Task DecodesABodyThatFits()
    {
        var exchange = Posting("application/json; charset=utf-8", """{"customerId":"42","quantity":3}""");

        var preview = await HttpApi.BodyOfAsync<PreviewRequest>(exchange.HttpContext);

        Assert.Equal(new PreviewRequest { CustomerId = "42", Quantity = 3 }, preview);
    }

    [Fact]
    public async Task RefusesNullForTheRequest()
    {
        await Assert.ThrowsAsync<ArgumentNullException>("httpContext", () => HttpApi.BodyOfAsync<PreviewRequest>(null!));
    }

    // Requiring JSON shuts out a form of another site, which can only send urlencoded, multipart,
    // or plain text, so the media type is parsed rather than matched as a substring, which
    // "text/plain; application/json" would pass.
    [Theory]
    [InlineData(null, "The Content-Type is required.")]
    [InlineData("text/plain", "The media type 'text/plain' is not application/json.")]
    [InlineData("Text/Plain", "The media type 'text/plain' is not application/json.")]
    [InlineData("text/plain; application/json", "The Content-Type 'text/plain; application/json' could not be parsed.")]
    [InlineData("not a media type at all;;;", "The Content-Type 'not a media type at all;;;' could not be parsed.")]
    [InlineData("application/merge-patch+json", "The media type 'application/merge-patch+json' is not application/json.")]
    [InlineData("application/problem+json", "The media type 'application/problem+json' is not application/json.")]
    public async Task RejectsABodyThatDoesNotClaimToBeJson(string? contentType, string message)
    {
        var exchange = Posting(contentType, """{"customerId":"42"}""");

        var exception = await Assert.ThrowsAsync<UnsupportedMediaTypeException>(() => HttpApi.BodyOfAsync<PreviewRequest>(exchange.HttpContext));

        Assert.Equal(message, exception.Message);
    }

    // The media type comes first, so a body that does not claim to be JSON is refused as such,
    // without reading it, whatever reading it would have done.
    [Fact]
    public async Task RejectsABodyThatDoesNotClaimToBeJsonBeforeItReadsIt()
    {
        var exchange = new Exchange().WithBody("text/plain", new FailingStream(new IOException("The connection broke.")));

        var exception = await Assert.ThrowsAsync<UnsupportedMediaTypeException>(() => HttpApi.BodyOfAsync<PreviewRequest>(exchange.HttpContext));

        Assert.Equal("The media type 'text/plain' is not application/json.", exception.Message);
    }

    [Fact]
    public async Task TakesTheMediaTypeRegardlessOfCase()
    {
        var exchange = Posting("Application/JSON", """{"customerId":"42"}""");

        var preview = await HttpApi.BodyOfAsync<PreviewRequest>(exchange.HttpContext);

        Assert.Equal("42", preview.CustomerId);
    }

    [Fact]
    public async Task RejectsABodyOverTheLimit()
    {
        var exchange = Posting("application/json", $$"""{"customerId":"{{new string('a', HttpApi.MaxRequestBody)}}"}""");

        var exception = await Assert.ThrowsAsync<RequestTooLargeException>(() => HttpApi.BodyOfAsync<PreviewRequest>(exchange.HttpContext));

        Assert.Equal("The request body is too large, since at most 1048576 bytes are read.", exception.Message);
    }

    [Fact]
    public async Task ReadsABodyAtTheLimit()
    {
        const string Prefix = "{\"customerId\":\"";
        const string Suffix = "\"}";
        var padding = new string('a', HttpApi.MaxRequestBody - Prefix.Length - Suffix.Length);
        var exchange = Posting("application/json", Prefix + padding + Suffix);

        var preview = await HttpApi.BodyOfAsync<PreviewRequest>(exchange.HttpContext);

        Assert.Equal(padding, preview.CustomerId);
    }

    // A server may cut the body off at a limit of its own, below that of the kit, such as one that
    // Kestrel or the RequestSizeLimit of an endpoint sets, and fails with an exception of its own.
    [Fact]
    public async Task RejectsABodyOverTheLimitOfTheServer()
    {
        foreach (var bodyOf in new Func<HttpContext, Task>[] { HttpApi.BodyOfAsync<PreviewRequest>, HttpApi.BodyOfAsync<NoBody> })
        {
            var exchange = new Exchange().WithBody("application/json", ServerLimit.Exceeded(10));
            ServerLimit.Set(exchange.HttpContext, 10);

            var exception = await Assert.ThrowsAsync<RequestTooLargeException>(() => bodyOf(exchange.HttpContext));

            Assert.Equal("The request body is too large, since at most 10 bytes are read.", exception.Message);
            Assert.IsType<BadHttpRequestException>(exception.InnerException);
        }
    }

    // Without the limit, the text cannot name it.
    [Fact]
    public async Task RejectsABodyOverALimitOfTheServerThatItDoesNotName()
    {
        var exchange = new Exchange().WithBody("application/json", ServerLimit.Exceeded(10));

        var exception = await Assert.ThrowsAsync<RequestTooLargeException>(() => HttpApi.BodyOfAsync<PreviewRequest>(exchange.HttpContext));

        Assert.Equal("The request body exceeds the limit of the server.", exception.Message);
    }

    // The exception of reading is the reader's, such as that of a middleware that decompresses the
    // body, whose text names its own details, so the caller is told in words of the kit.
    [Fact]
    public async Task RejectsABodyThatCannotBeRead()
    {
        var broken = new IOException("The connection broke.");
        var exchange = new Exchange().WithBody("application/json", new FailingStream(broken));

        var exception = await Assert.ThrowsAsync<MalformedRequestException>(() => HttpApi.BodyOfAsync<PreviewRequest>(exchange.HttpContext));

        Assert.Equal("The body could not be read.", exception.Message);
        Assert.Same(broken, exception.InnerException);
    }

    // A caller who went away is no mistake in the request.
    [Fact]
    public async Task PassesOnTheEndOfTheRequestWhileReading()
    {
        using var requestAborted = new CancellationTokenSource();
        var body = new FailingStream(new OperationCanceledException(requestAborted.Token));
        var exchange = new Exchange().WithBody("application/json", body);
        exchange.HttpContext.RequestAborted = requestAborted.Token;

        await Assert.ThrowsAsync<OperationCanceledException>(() => HttpApi.BodyOfAsync<PreviewRequest>(exchange.HttpContext));

        Assert.Equal(requestAborted.Token, body.HandedOver);
    }

    [Fact]
    public async Task AnswersABodyThatAMiddlewareFailsToReadWithoutTheWordsOfTheMiddleware()
    {
        Exception? failure = null;
        await using var application = await TestApplication.StartAsync(application =>
        {
            application.UseRequestDecompression();
            application.MapPost("/preview", async (HttpContext httpContext) =>
            {
                try
                {
                    await HttpApi.BodyOfAsync<PreviewRequest>(httpContext);
                }
                catch (Exception exception)
                {
                    failure = exception;
                    await HttpApi.RespondErrorAsync(httpContext, exception);
                }
            });
        }, services => services.AddRequestDecompression());

        // The checksum is in the last eight bytes, before the length.
        var corrupt = Gzipped("""{"customerId":"42"}""");
        corrupt[^8] ^= 0xff;

        using var content = new ByteArrayContent(corrupt);
        content.Headers.ContentType = new("application/json");
        content.Headers.ContentEncoding.Add("gzip");
        using var response = await application.GetTestClient().PostAsync(new Uri("/preview", UriKind.Relative), content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("""{"message":"The body could not be read."}""" + "\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.IsType<InvalidDataException>(Assert.IsType<MalformedRequestException>(failure).InnerException);
    }

    // The TestServer of ASP.NET Core does not enforce the limit, so the request goes to Kestrel.
    [Fact]
    public async Task AnswersABodyOverTheLimitOfTheServerWith413()
    {
        await using var application = await TestApplication.StartOnKestrelAsync(application =>
        {
            application.MapPost("/preview", async (HttpContext httpContext) =>
            {
                try
                {
                    await HttpApi.BodyOfAsync<PreviewRequest>(httpContext);
                }
                catch (Exception exception)
                {
                    await HttpApi.RespondErrorAsync(httpContext, exception);
                }
            }).WithMetadata(new RequestSizeLimitAttribute(10));
        });

        using var client = new HttpClient { BaseAddress = new Uri(application.Urls.First()) };
        using var content = new StringContent("""{"customerId":"42"}""", Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(new Uri("/preview", UriKind.Relative), content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("""{"message":"The request body is too large, since at most 10 bytes are read."}""" + "\n", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static byte[] Gzipped(string text)
    {
        using var compressed = new MemoryStream();
        using (var writer = new GZipStream(compressed, CompressionMode.Compress))
        {
            writer.Write(Encoding.UTF8.GetBytes(text));
        }

        return compressed.ToArray();
    }
}
