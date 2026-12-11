using System;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static ArchitectureKit.Tests.QueryRoutes;
using static ArchitectureKit.Tests.TestRequests;

namespace ArchitectureKit.Tests;

// The answers of a query route, for each way of reading its view: without a reading (Q), with a
// revisioned one (R), and with an awaiting one (A), as in every other language of the kit.
public class QueryRouteTests
{
    public static TheoryData<string> Kinds => ["Q", "R", "A"];

    public static TheoryData<string> WaitingKinds => ["R", "A"];

    public static TheoryData<string> KindsWithoutAwaiting => ["Q", "R"];

    [Fact]
    public async Task AnswersWithTheResult()
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Listing(view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: AsGolo);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("no-store", CacheControlOf(response));
        Assert.Equal(JsonOf(application, new[] { "first", "second", "third" }), await BodyOf(response));
        Assert.Empty(Logs(application));
    }

    [Fact]
    public async Task PassesTheParametersOfTheRequest()
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Listing(view)));

        using var response = await SendAsync(application, "QUERY", "/notes?limit=2", headers: AsGolo);

        Assert.Equal(JsonOf(application, new[] { "first", "second" }), await BodyOf(response));
    }

    // Parameters that do not fit are a mistake of the request, which the function that turns the
    // request into a query says with a MalformedRequestException, since any other exception is a
    // mistake of the application.
    [Fact]
    public async Task AnswersParametersThatDoNotFit()
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Listing(view)));

        using var response = await SendAsync(application, "QUERY", "/notes?limit=abc", headers: AsGolo);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(MessageOf(application, "The limit must be a number."), await BodyOf(response));
        Assert.Empty(Logs(application));
    }

    // The fixed text keeps the reason why no user was given to the server, which logs it.
    [Theory]
    [MemberData(nameof(KindsWithoutAwaiting))]
    public async Task NeedsAUser(string kind)
    {
        var view = new SpyView("3");
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Answering(0), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(MessageOf(application, "The request is unauthorized."), await BodyOf(response));
        var log = Assert.Single(Logs(application));
        Assert.Equal(101, log.Id.Id);
        Assert.Equal("No user is given.", log.Exception?.Message);
        Assert.Equal("QUERY", log.StructuredState?.Single(entry => entry.Key == "Method").Value);
        Assert.Equal("/notes", log.StructuredState?.Single(entry => entry.Key == "Route").Value);
    }

    [Fact]
    public async Task AnswersAQueryWithoutItemsWithNotFound()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", ToListNotes, (ListNotes _, CancellationToken _) => Task.FromException<int>(new NoItemsException())));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: AsGolo);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(MessageOf(application, "The requested resource was not found."), await BodyOf(response));
        Assert.Equal(101, Assert.Single(Logs(application)).Id.Id);
    }

    // A conflict may name internals, such as the subject that a precondition guarded, so it is
    // answered with a fixed text.
    [Theory]
    [MemberData(nameof(KindsWithoutAwaiting))]
    public async Task AnswersAConflictWithAFixedText(string kind)
    {
        var view = new SpyView("3");
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", ToListNotes, (ListNotes _, CancellationToken _) => Task.FromException<int>(new ConflictException("The subject '/tenants/acme-bank/books/42' has changed.")), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: AsGolo);
        var body = await BodyOf(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(MessageOf(application, "The data has changed since it was read."), body);
        Assert.DoesNotContain("acme-bank", body, StringComparison.Ordinal);
        Assert.Equal(101, Assert.Single(Logs(application)).Id.Id);
    }

    public static TheoryData<string, string> ResultsThatCannotBeEncoded
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var kind in new[] { "Q", "R", "A" })
            {
                foreach (var result in new[] { "NaN", "not found", "without a status", "transient" })
                {
                    data.Add(kind, result);
                }
            }

            return data;
        }
    }

    // A result that cannot be encoded is a mistake of the application, whatever the encoding threw,
    // which is answered with 500, and without the revision of an answer that never came.
    [Theory]
    [MemberData(nameof(ResultsThatCannotBeEncoded))]
    public async Task AnswersAResultThatCannotBeEncoded(string kind, string result)
    {
        var view = new SpyView("4");
        object value = result == "NaN" ? new[] { double.NaN } : new Exploding(result);
        await using var application = await StartAsync(
            endpoints => endpoints.MapQuery("/notes", ToListNotes, Answering(value), ReadingOf(kind, view)),
            services => services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new ExplodingConverter())));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: AsGolo);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(MessageOf(application, InternalText), await BodyOf(response));
        Assert.Equal("no-store", CacheControlOf(response));
        Assert.False(response.Headers.Contains("Revision"));
        Assert.Null(response.Headers.ETag);

        var log = Assert.Single(Logs(application));
        Assert.Equal(100, log.Id.Id);
        Assert.Equal("The result could not be encoded.", log.Exception?.Message);
        Assert.IsType(result switch
        {
            "NaN" => typeof(ArgumentException),
            "not found" => typeof(NotFoundException),
            "transient" => typeof(TransientException),
            _ => typeof(InvalidOperationException),
        }, log.Exception?.InnerException);
    }

    public static TheoryData<string, string> OtherMethods
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var kind in new[] { "Q", "R", "A" })
            {
                foreach (var method in new[] { "GET", "HEAD", "POST", "OPTIONS" })
                {
                    data.Add(kind, method);
                }
            }

            return data;
        }
    }

    // A query is only ever asked with QUERY. ASP.NET Core answers a request with any other method
    // itself, and names the method that the route takes.
    [Theory]
    [MemberData(nameof(OtherMethods))]
    public async Task AnswersOnlyQuery(string kind, string method)
    {
        var view = new SpyView("3");
        var builds = 0;
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", (HttpContext httpContext, NoBody _, string user) =>
            {
                builds++;

                return new ListNotes(10, user);
            }, Answering(0), ReadingOf(kind, view)));

        using var response = await SendAsync(application, method, "/notes", headers: AsGolo);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(["QUERY"], response.Content.Headers.Allow);
        Assert.Equal(0, builds);
    }

    // A browser cannot send QUERY on its own, so a download needs a handler of the application, which
    // answers the query in a format of its own.
    [Fact]
    public async Task AnswersADownloadInAHandlerOfItsOwn()
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints =>
            endpoints.MapGet("/notes/export", async (HttpContext httpContext) =>
            {
                try
                {
                    var texts = await HttpApi.AskAsync(httpContext, (HttpContext _, NoBody _, string user) => new ListNotes(10, user), Listing(view));
                    httpContext.Response.ContentType = "text/plain";
                    await httpContext.Response.WriteAsync(string.Concat(texts.Select(text => $"{text}\n")));
                }
                catch (Exception exception)
                {
                    await HttpApi.RespondErrorAsync(httpContext, exception);
                }
            }));

        using var response = await SendAsync(application, "GET", "/notes/export", headers: AsGolo);

        Assert.Equal("first\nsecond\nthird\n", await BodyOf(response));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ReadsTheBody(string kind)
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", (HttpContext _, LimitRequest request, string user) => new ListNotes(request.Limit, user), Listing(view), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", """{"limit":2}""", AsGolo);

        Assert.Equal(JsonOf(application, new[] { "first", "second" }), await BodyOf(response));
    }

    // The body is read before the request is turned into a query, and before the query waits for
    // its view, so a body that does not fit costs nothing else.
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AnswersABodyThatDoesNotFitBeforeAnythingElse(string kind)
    {
        var view = new SpyView("4");
        var builds = 0;
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", (HttpContext _, LimitRequest request, string user) =>
            {
                builds++;

                return new ListNotes(request.Limit, user);
            }, Answering(0), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", """{"limt":2}""", AsGolo, ("Wait-For-Revision", "4"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(MessageOf(application, "The field 'limt' is unknown."), await BodyOf(response));
        Assert.Equal("no-store", CacheControlOf(response));
        Assert.False(response.Headers.Contains("Revision"));
        Assert.Null(response.Headers.ETag);
        Assert.Equal(0, builds);
        Assert.Empty(view.Log);
    }

    // The user comes first, so that a caller who is not allowed in learns nothing about the body.
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task DeterminesTheUserBeforeTheBody(string kind)
    {
        var view = new SpyView("4");
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", (HttpContext _, LimitRequest request, string user) => new ListNotes(request.Limit, user), Answering(0), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", "not even JSON");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AnswersABodyThatDoesNotFitInAHandlerOfItsOwn()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapMethods("/notes", [HttpMethods.Query], async (HttpContext httpContext) =>
            {
                try
                {
                    var count = await HttpApi.AskAsync(httpContext, (HttpContext _, LimitRequest request, string user) => new ListNotes(request.Limit, user), Answering(0));
                    await HttpApi.RespondResultAsync(httpContext, count);
                }
                catch (Exception exception)
                {
                    await HttpApi.RespondErrorAsync(httpContext, exception);
                }
            }));

        using var response = await SendAsync(application, "QUERY", "/notes", """{"limt":2}""", AsGolo);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(MessageOf(application, "The field 'limt' is unknown."), await BodyOf(response));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AcceptsNoBody(string kind)
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Listing(view), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: AsGolo);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task RefusesABodyOnARouteWithoutOne(string kind)
    {
        var view = new SpyView("4");
        var builds = 0;
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", (HttpContext _, NoBody _, string user) =>
            {
                builds++;

                return new ListNotes(10, user);
            }, Answering(0), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", """{"limit":2}""", AsGolo);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(MessageOf(application, "This route takes no body, so the body has to be empty, or {}."), await BodyOf(response));
        Assert.Equal(0, builds);
    }

    // A browser sends QUERY from another origin only once CORS allows it, also without a body, so
    // a query that takes no body is answered for a browser frontend on another origin as well.
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AnswersARequestWithoutABodyFromAnotherOrigin(string kind)
    {
        var view = new SpyView("4");
        var builds = 0;
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", (HttpContext _, NoBody _, string user) =>
            {
                builds++;

                return new ListNotes(10, user);
            }, Answering(0), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: [AsGolo, ("Sec-Fetch-Site", "cross-site"), ("Origin", "https://other.example"), ("Wait-For-Revision", "4")]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, builds);
    }

    // A handler of your own may answer a query with any method, and the check depends on the method
    // of the request, so one that may change something, such as POST, is refused from another
    // origin, while QUERY passes.
    [Theory]
    [InlineData("QUERY", false)]
    [InlineData("POST", true)]
    public async Task ChecksTheOriginOfARequestWithoutABodyInAHandlerOfItsOwnByItsMethod(string method, bool isRefused)
    {
        var exchange = new Exchange(method, "/notes", services => services.AddPublicHttpApi())
            .WithHeader("Sec-Fetch-Site", "cross-site")
            .WithHeader("Origin", "https://evil.example");

        var asking = HttpApi.AskAsync(exchange.HttpContext, (HttpContext _, NoBody _, NoUser _) => new ListNotes(10, "anyone"), Answering(0));

        if (isRefused)
        {
            await Assert.ThrowsAsync<ForbiddenException>(() => asking);
        }
        else
        {
            await asking;
        }
    }

    // A transient failure of determining the user may name internals, such as the address of a
    // session store, so the caller is told the fixed text, and the server logs the details.
    [Theory]
    [MemberData(nameof(KindsWithoutAwaiting))]
    public async Task AnswersATransientFailureOfDeterminingTheUserWithoutItsDetails(string kind)
    {
        var view = new SpyView("3");
        await using var application = await TestApplication.StartAsync(
            endpoints => endpoints.MapQuery("/notes", ToListNotes, Answering(0), ReadingOf(kind, view)),
            services => services.AddHttpApi<string>((_, _) => throw new TransientException("The session store at redis://10.0.3.9 is down.")));

        using var response = await SendAsync(application, "QUERY", "/notes");
        var body = await BodyOf(response);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(MessageOf(application, InternalText), body);
        Assert.DoesNotContain("redis", body, StringComparison.Ordinal);
        Assert.Equal(100, Assert.Single(Logs(application)).Id.Id);
    }

    public static TheoryData<string, string, int, string, int> FailuresOfTurningTheRequestIntoAQuery
    {
        get
        {
            var data = new TheoryData<string, string, int, string, int>();
            foreach (var kind in new[] { "Q", "R" })
            {
                foreach (var (failure, status, message, logId) in ExampleFailures.AnsweredBeforeRunning)
                {
                    data.Add(kind, failure, status, message, logId);
                }
            }

            return data;
        }
    }

    // A failure of turning the request into a query is answered as any other failure, apart from an
    // unknown outcome and a view that did not catch up, which came before the query ran, and the
    // query is not answered.
    [Theory]
    [MemberData(nameof(FailuresOfTurningTheRequestIntoAQuery))]
    public async Task AnswersAFailureOfTurningTheRequestIntoAQuery(string kind, string failure, int status, string message, int logId)
    {
        var view = new SpyView("3");
        var exception = ExampleFailures.Of(failure);
        var answers = 0;
        Func<HttpContext, NoBody, string, ListNotes> toQuery = (_, _, _) => throw exception;
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", toQuery, (ListNotes _, CancellationToken _) =>
            {
                answers++;

                return Task.FromResult(0);
            }, ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: AsGolo);

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(MessageOf(application, message), await BodyOf(response));
        Assert.Equal(0, answers);

        if (logId == 0)
        {
            Assert.Empty(Logs(application));

            return;
        }

        var log = Assert.Single(Logs(application));
        Assert.Equal(logId, log.Id.Id);
        Assert.Same(exception, log.Exception);
    }

    public static TheoryData<string, string, string> FailuresBeforeTheQueryRan
    {
        get
        {
            var data = new TheoryData<string, string, string>();
            foreach (var kind in new[] { "Q", "R", "A" })
            {
                foreach (var failure in new[] { "outcome unknown", "not caught up" })
                {
                    foreach (var source in new[] { "turning the request into a query", "determining the user" })
                    {
                        data.Add(kind, failure, source);
                    }
                }
            }

            return data;
        }
    }

    // An unknown outcome, or a view that did not catch up, before the query ran says nothing about
    // the query, so it is answered as any other internal failure.
    [Theory]
    [MemberData(nameof(FailuresBeforeTheQueryRan))]
    public async Task AnswersAFailureBeforeTheQueryRanAsAnInternalFailure(string kind, string failure, string source)
    {
        var view = new SpyView("3");
        var exception = ExampleFailures.Of(failure);
        var answers = 0;
        Func<HttpContext, NoBody, string, ListNotes> toQuery = source == "determining the user" ? ToListNotes : (_, _, _) => throw exception;
        await using var application = await TestApplication.StartAsync(
            endpoints => endpoints.MapQuery("/notes", toQuery, (ListNotes _, CancellationToken _) =>
            {
                answers++;

                return Task.FromResult(0);
            }, ReadingOf(kind, view)),
            services => services.AddHttpApi<string>((_, _) => source == "determining the user" ? Task.FromException<string>(exception) : Task.FromResult("golo")));

        using var response = await SendAsync(application, "QUERY", "/notes");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(MessageOf(application, InternalText), await BodyOf(response));
        Assert.Equal(0, answers);
        var log = Assert.Single(Logs(application));
        Assert.Equal(100, log.Id.Id);
        Assert.Same(exception, log.Exception);
    }

    // An exception without a status of its own is a mistake of the application, which is answered
    // with 500, and logged, without a revision.
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AnswersAFailureOfTheAnswer(string kind)
    {
        var view = new SpyView("3");
        var exception = new InvalidOperationException("The index is gone.");
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", ToListNotes, (ListNotes _, CancellationToken _) => Task.FromException<int>(exception), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: AsGolo);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(MessageOf(application, InternalText), await BodyOf(response));
        Assert.Equal("no-store", CacheControlOf(response));
        Assert.False(response.Headers.Contains("Revision"));
        Assert.Null(response.Headers.ETag);
        var log = Assert.Single(Logs(application));
        Assert.Equal(100, log.Id.Id);
        Assert.Same(exception, log.Exception);
        Assert.Equal("/notes", log.StructuredState?.Single(entry => entry.Key == "Route").Value);
    }

    // An unknown outcome of answering the query is one of the request, which the caller has to
    // learn.
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task AnswersAnUnknownOutcomeOfTheAnswerAsOne(string kind)
    {
        var view = new SpyView("3");
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", ToListNotes, (ListNotes _, CancellationToken _) => Task.FromException<int>(new OutcomeUnknownException("The read timed out.")), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: AsGolo);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(MessageOf(application, "The request may have succeeded, but its outcome is unknown."), await BodyOf(response));
        Assert.Equal(100, Assert.Single(Logs(application)).Id.Id);
    }

    [Fact]
    public async Task AnswersAnUnknownOutcomeOfTheAnswerInAHandlerOfItsOwnAsOne()
    {
        var exchange = new Exchange("QUERY", "/notes", services => services.AddPublicHttpApi());

        var exception = await Assert.ThrowsAsync<OutcomeUnknownException>(() =>
            HttpApi.AskAsync(exchange.HttpContext, (HttpContext _, NoBody _, NoUser _) => new ListNotes(10, "anyone"), (ListNotes _, CancellationToken _) => Task.FromException<int>(new OutcomeUnknownException("The read timed out."))));
        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(500, exchange.Status);
        Assert.Equal("The request may have succeeded, but its outcome is unknown.", exchange.Message);
        Assert.Equal(100, Assert.Single(exchange.Logs).Id.Id);
    }

    [Theory]
    [MemberData(nameof(WaitingKinds))]
    public async Task AnswersAViewThatFailsWhileWaiting(string kind)
    {
        var exception = new InvalidOperationException("The view is broken.");
        var view = new SpyView("3", waitFailure: exception);
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Answering(0), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: [AsGolo, ("Wait-For-Revision", "7")]);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(MessageOf(application, InternalText), await BodyOf(response));
        var log = Assert.Single(Logs(application));
        Assert.Same(exception, log.Exception);
        Assert.Equal("QUERY", log.StructuredState?.Single(entry => entry.Key == "Method").Value);
        Assert.Equal("/notes", log.StructuredState?.Single(entry => entry.Key == "Route").Value);
    }

    // The log entry holds the stack of the exception, which tells where the mistake is.
    [Fact]
    public async Task AnswersAFailureOfAnAnswerInAHandlerOfItsOwnWithItsStack()
    {
        // The answer is set apart from the handler, since the analyzer of ASP.NET Core takes the
        // task that it returns for the one of the handler.
        Func<ListNotes, CancellationToken, Task<int>> answer = (_, _) => FailingExportAsync();
        await using var application = await StartAsync(endpoints =>
            endpoints.MapGet("/notes/export", async (HttpContext httpContext) =>
            {
                try
                {
                    await HttpApi.AskAsync(httpContext, (HttpContext _, NoBody _, string user) => new ListNotes(10, user), answer);
                }
                catch (Exception exception)
                {
                    await HttpApi.RespondErrorAsync(httpContext, exception);
                }
            }));

        using var response = await SendAsync(application, "GET", "/notes/export", headers: AsGolo);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var log = Assert.Single(Logs(application));
        Assert.Equal(100, log.Id.Id);
        Assert.Contains(nameof(FailingExportAsync), log.Exception?.StackTrace, StringComparison.Ordinal);
    }

    private static async Task<int> FailingExportAsync()
    {
        await Task.Yield();

        throw new InvalidOperationException("The export is broken.");
    }

    // A missing argument of AskAsync is a mistake of the application, which its handler answers as
    // any other one.
    [Theory]
    [InlineData("toQuery")]
    [InlineData("answer")]
    public async Task AnswersAMissingArgumentInAHandlerOfItsOwn(string missing)
    {
        Func<HttpContext, NoBody, string, ListNotes>? toQuery = missing == "toQuery" ? null : ToListNotes;
        Func<ListNotes, CancellationToken, Task<int>>? answer = missing == "answer" ? null : Answering(0);
        await using var application = await StartAsync(endpoints =>
            endpoints.MapGet("/notes/export", async (HttpContext httpContext) =>
            {
                try
                {
                    // The null-forgiving operators pass what a caller without nullable reference
                    // types can pass.
                    await HttpApi.AskAsync(httpContext, toQuery!, answer!);
                }
                catch (Exception exception)
                {
                    await HttpApi.RespondErrorAsync(httpContext, exception);
                }
            }));

        using var response = await SendAsync(application, "GET", "/notes/export", headers: AsGolo);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var log = Assert.Single(Logs(application));
        Assert.Equal(missing, Assert.IsType<ArgumentNullException>(log.Exception).ParamName);
    }

    // What the answer varies with is a function of the application, whose mistake is answered as
    // any other one, without a revision.
    [Fact]
    public async Task AnswersAFailureOfWhatTheAnswerVariesWith()
    {
        var view = new SpyView("3");
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", ToListNotes, Answering(0), Reading.Revisioned(view).Varying(_ => throw new InvalidOperationException("The day is unknown."))));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: AsGolo);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.False(response.Headers.Contains("Revision"));
        Assert.Null(response.Headers.ETag);
        Assert.Equal(100, Assert.Single(Logs(application)).Id.Id);
    }

    // The answer is encoded before anything is written, so a failure is answered with the message
    // alone.
    [Fact]
    public async Task WritesNothingBeforeAResultThatCannotBeEncoded()
    {
        await using var application = await StartAsync(
            endpoints => endpoints.MapQuery("/notes", ToListNotes, Answering(new object[] { "first", new Exploding("without a status") })),
            services => services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new ExplodingConverter())));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: AsGolo);

        Assert.Equal(MessageOf(application, InternalText), await BodyOf(response));
    }

    // A value whose encoding throws the exception that its name says.
    public sealed record Exploding(string Failure);

    private sealed class ExplodingConverter : JsonConverter<Exploding>
    {
        public override Exploding Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, Exploding value, JsonSerializerOptions options) =>
            throw value.Failure switch
            {
                "not found" => new NotFoundException("The note was not found."),
                "transient" => new TransientException("The cache is down."),
                _ => new InvalidOperationException("The note cannot be written."),
            };
    }
}
