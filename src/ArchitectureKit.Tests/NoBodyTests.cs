using System;
using System.IO;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Xunit;

namespace ArchitectureKit.Tests;

public class NoBodyTests
{
    private const string TakesNoBody = "This route takes no body, so the body has to be empty, or {}.";

    private const string FromAnotherOrigin = "A request without a body is not accepted from another origin.";

    private sealed record TextRequest(string Text);

    private sealed record EmptyRequest;

    private static Exchange Closing(string? contentType, string body) => new Exchange(route: "/notes/{id}/close").WithBody(contentType, body);

    private static Exchange FromOrigin(Exchange exchange, string? secFetchSite, string? origin)
    {
        if (secFetchSite is not null)
        {
            exchange.WithHeader("Sec-Fetch-Site", secFetchSite);
        }

        if (origin is not null)
        {
            exchange.WithHeader("Origin", origin);
        }

        return exchange;
    }

    // The Content-Type does not matter, since there is no body for it to describe, and a caller may
    // send {} out of habit.
    [Theory]
    [InlineData(null, "")]
    [InlineData("application/json", "")]
    [InlineData("application/x-www-form-urlencoded", "")]
    [InlineData("not a media type at all;;;", "")]
    [InlineData("application/json", "{}")]
    [InlineData(null, "{}")]
    [InlineData("text/plain", "{}")]
    [InlineData("application/json", " { \t}\r\n")]
    public async Task AcceptsAnEmptyBodyOrAnEmptyObjectWhateverTheContentTypeSays(string? contentType, string body)
    {
        var exchange = Closing(contentType, body);

        var noBody = await HttpApi.BodyOfAsync<NoBody>(exchange.HttpContext);

        Assert.Equal(default, noBody);
    }

    [Theory]
    [InlineData("application/json", """{"text":"hello"}""")]
    [InlineData(null, """{"text":"hello"}""")]
    [InlineData("application/json", "null")]
    [InlineData("application/json", "[]")]
    [InlineData("application/json", "\"hello\"")]
    [InlineData("application/json", "0")]
    [InlineData("application/json", "{} {}")]
    [InlineData("application/json", "not json")]
    [InlineData(null, "not json")]
    [InlineData("application/x-www-form-urlencoded", "text=hello")]
    [InlineData(null, " \n")]
    [InlineData(null, " ")]
    public async Task RefusesAnyOtherBodyAndSaysThatItTakesNone(string? contentType, string body)
    {
        var exchange = Closing(contentType, body);

        var exception = await Assert.ThrowsAsync<MalformedRequestException>(() => HttpApi.BodyOfAsync<NoBody>(exchange.HttpContext));

        Assert.Equal(TakesNoBody, exception.Message);
    }

    // A record without members is not NoBody, so it is read by the strict rules, as every other
    // type is.
    [Fact]
    public async Task StillRequiresJsonAndABodyForAnEmptyRecordOtherThanNoBody()
    {
        var withoutContentType = await Assert.ThrowsAsync<UnsupportedMediaTypeException>(() => HttpApi.BodyOfAsync<EmptyRequest>(Closing(null, "{}").HttpContext));
        var withEmptyBody = await Assert.ThrowsAsync<MalformedRequestException>(() => HttpApi.BodyOfAsync<EmptyRequest>(Closing("application/json", "").HttpContext));

        Assert.Equal("The Content-Type is required.", withoutContentType.Message);
        Assert.Equal("The body is empty.", withEmptyBody.Message);
    }

    [Fact]
    public async Task ReadsNoMoreThanTheLimit()
    {
        var exchange = Closing(null, "{" + new string(' ', HttpApi.MaxRequestBody) + "}");

        var exception = await Assert.ThrowsAsync<RequestTooLargeException>(() => HttpApi.BodyOfAsync<NoBody>(exchange.HttpContext));

        Assert.Equal("The request body is too large, since at most 1048576 bytes are read.", exception.Message);
    }

    [Fact]
    public async Task ReadsAnEmptyObjectAtTheLimit()
    {
        var exchange = Closing(null, "{" + new string(' ', HttpApi.MaxRequestBody - 2) + "}");

        await HttpApi.BodyOfAsync<NoBody>(exchange.HttpContext);
    }

    [Fact]
    public async Task RefusesABodyThatCannotBeRead()
    {
        var broken = new IOException("The connection broke.");
        var exchange = new Exchange(route: "/notes/{id}/close").WithBody(null, new FailingStream(broken));

        var exception = await Assert.ThrowsAsync<MalformedRequestException>(() => HttpApi.BodyOfAsync<NoBody>(exchange.HttpContext));

        Assert.Equal("The body could not be read.", exception.Message);
        Assert.Same(broken, exception.InnerException);
    }

    [Theory]
    [InlineData("", 200)]
    [InlineData("{}", 200)]
    [InlineData("""{"text":"hello"}""", 400)]
    public async Task AnswersWithTheStatusesOfACommand(string body, int status)
    {
        Assert.Equal(status, HttpApi.StatusFor(await FailureOfAsync(Closing(null, body))));
    }

    [Fact]
    public async Task AnswersABodyTooLargeWithTheStatusOfACommand()
    {
        Assert.Equal(413, HttpApi.StatusFor(await FailureOfAsync(Closing(null, new string(' ', HttpApi.MaxRequestBody + 1)))));
    }

    // A browser that sends a request from another origin says so with Sec-Fetch-Site, or, if it is
    // older, with an Origin whose host differs from Host.
    [Theory]
    [InlineData("another site", "cross-site", "https://elsewhere.example")]
    [InlineData("another subdomain of the same site", "same-site", "https://admin.example.com")]
    [InlineData("an old browser on another host", null, "https://elsewhere.example")]
    [InlineData("an old browser on the same host, behind another port", null, "http://example.com:8080")]
    [InlineData("a page without an origin of its own, such as a sandboxed frame", null, "null")]
    public async Task RefusesARequestFromAnotherOrigin(string label, string? secFetchSite, string? origin)
    {
        var exchange = FromOrigin(Closing(null, ""), secFetchSite, origin);

        var exception = await Assert.ThrowsAsync<ForbiddenException>(() => HttpApi.BodyOfAsync<NoBody>(exchange.HttpContext));

        Assert.True(exception.Message == FromAnotherOrigin, $"{label}: {exception.Message}");
    }

    [Theory]
    [InlineData("the same origin", "same-origin", "http://example.com")]
    [InlineData("an address the user typed in", "none", null)]
    [InlineData("no such headers, as from curl", null, null)]
    [InlineData("an old browser on the same host", null, "http://example.com")]
    public async Task AcceptsARequestFromTheSameOrigin(string label, string? secFetchSite, string? origin)
    {
        var exchange = FromOrigin(Closing(null, ""), secFetchSite, origin);

        var exception = await FailureOfAsync(exchange);

        Assert.True(exception is null, $"{label}: {exception?.Message}");
    }

    [Fact]
    public async Task ComparesTheHostOfTheOriginWithThatOfTheRequestIncludingItsPort()
    {
        var exchange = FromOrigin(Closing(null, ""), null, "http://example.com:8080");
        exchange.HttpContext.Request.Host = new("example.com:8080");

        await HttpApi.BodyOfAsync<NoBody>(exchange.HttpContext);
    }

    [Fact]
    public async Task RefusesAnotherOriginBeforeItReadsTheBody()
    {
        var bodies = new Func<Stream>[]
        {
            () => new MemoryStream("""{"text":"hello"}"""u8.ToArray()),
            () => new MemoryStream(new byte[HttpApi.MaxRequestBody + 1]),
            () => new FailingStream(new IOException("The connection broke.")),
        };

        foreach (var body in bodies)
        {
            var exchange = FromOrigin(new Exchange(route: "/notes/{id}/close").WithBody("application/json", body()), "cross-site", null);

            var exception = await Assert.ThrowsAsync<ForbiddenException>(() => HttpApi.BodyOfAsync<NoBody>(exchange.HttpContext));

            Assert.Equal(FromAnotherOrigin, exception.Message);
        }
    }

    // These methods must not change anything, so a handler of your own that answers a query with
    // GET, such as a download, passes from any origin. QUERY is no such method in the check, since
    // the browser does not treat it as one.
    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    [InlineData("OPTIONS")]
    public async Task LetsGetHeadAndOptionsPassWhichMustNotChangeAnything(string method)
    {
        var exchange = FromOrigin(new Exchange(method, "/notes/{id}"), "cross-site", null);

        await HttpApi.BodyOfAsync<NoBody>(exchange.HttpContext);
    }

    [Fact]
    public async Task RefusesAQueryFromAnotherOrigin()
    {
        var exchange = FromOrigin(new Exchange("QUERY", "/notes/{id}"), "cross-site", null);

        await Assert.ThrowsAsync<ForbiddenException>(() => HttpApi.BodyOfAsync<NoBody>(exchange.HttpContext));
    }

    // A form of another site cannot send JSON, so requiring it is what keeps such a request out.
    [Fact]
    public async Task AcceptsAnotherOriginForABody()
    {
        var exchange = FromOrigin(new Exchange().WithBody("application/json", """{"text":"hello"}"""), "cross-site", null);

        var body = await HttpApi.BodyOfAsync<TextRequest>(exchange.HttpContext);

        Assert.Equal(new TextRequest("hello"), body);
    }

    private static async Task<Exception?> FailureOfAsync(Exchange exchange)
    {
        try
        {
            await HttpApi.BodyOfAsync<NoBody>(exchange.HttpContext);

            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}
