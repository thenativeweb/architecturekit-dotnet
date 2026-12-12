using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ArchitectureKit.Tests;

public class AnswerTests
{
    private static readonly FindBooks Query = new("Dune");

    private static readonly Func<FindBooks, CancellationToken, Task<int>> NotAnswering =
        (_, _) => throw new InvalidOperationException("The query must not be answered.");

    [Fact]
    public async Task AnswersWithTheResultWithoutAReading()
    {
        var exchange = Asking();

        await HttpApi.AnswerAsync(exchange.HttpContext, Query, FindingBooks);

        Assert.Equal(200, exchange.Status);
        Assert.Equal("no-store", exchange.CacheControl);
        Assert.False(exchange.HttpContext.Response.Headers.ContainsKey("Revision"));
        Assert.False(exchange.HttpContext.Response.Headers.ContainsKey("ETag"));
        Assert.Equal("[\"Dune\"]\n", exchange.Body);
    }

    [Fact]
    public async Task HandsTheAnswerTheQueryAndTheTokenOfTheRequest()
    {
        var exchange = Asking();
        using var aborting = new CancellationTokenSource();
        exchange.HttpContext.RequestAborted = aborting.Token;
        (FindBooks Query, CancellationToken Token)? received = null;

        await HttpApi.AnswerAsync(exchange.HttpContext, Query, (FindBooks query, CancellationToken cancellationToken) =>
        {
            received = (query, cancellationToken);

            return Task.FromResult(0);
        });

        Assert.Equal(Query, received?.Query);
        Assert.Equal(aborting.Token, received?.Token);
    }

    // A failure is answered as by RespondErrorAsync, since answering is the last step of a handler,
    // where a cancellation while the caller is still there is a failure of the server.
    [Theory]
    [MemberData(nameof(ExampleFailures.WithTheirStatus), MemberType = typeof(ExampleFailures))]
    public async Task AnswersAFailureOfTheAnswer(string failure, int status)
    {
        var exchange = Asking();
        var view = new LoggingView("7");

        await HttpApi.AnswerAsync(exchange.HttpContext, Query, (FindBooks _, CancellationToken _) => Task.FromException<int>(ExampleFailures.Of(failure)), Reading.Revisioned(view));

        Assert.Equal(failure == "canceled" ? 503 : status, exchange.Status);
        Assert.Equal("no-store", exchange.CacheControl);
        Assert.False(exchange.HttpContext.Response.Headers.ContainsKey("Revision"));
        Assert.False(exchange.HttpContext.Response.Headers.ContainsKey("ETag"));
    }

    [Fact]
    public async Task AnswersARevisionedReadingWithItsRevisionAndItsTag()
    {
        var exchange = Asking();
        var view = new LoggingView("7");

        await HttpApi.AnswerAsync(exchange.HttpContext, Query, FindingBooks, Reading.Revisioned(view));

        Assert.Equal(200, exchange.Status);
        Assert.Equal("private, no-cache", exchange.CacheControl);
        Assert.Equal("7", exchange.HttpContext.Response.Headers["Revision"]);
        Assert.Equal(EntityTags.Of(exchange.HttpContext, "7", Query, varies: null), exchange.HttpContext.Response.Headers.ETag);
        Assert.Equal("[\"Dune\"]\n", exchange.Body);
    }

    // A view that has seen nothing has no revision that a caller could hold, so its answer is one
    // that no cache may keep.
    [Fact]
    public async Task AnswersARevisionedReadingOfAViewThatHasSeenNothingWithoutARevision()
    {
        var exchange = Asking();
        var view = new LoggingView(null);

        await HttpApi.AnswerAsync(exchange.HttpContext, Query, FindingBooks, Reading.Revisioned(view));

        Assert.Equal(200, exchange.Status);
        Assert.Equal("no-store", exchange.CacheControl);
        Assert.False(exchange.HttpContext.Response.Headers.ContainsKey("Revision"));
        Assert.False(exchange.HttpContext.Response.Headers.ContainsKey("ETag"));
    }

    [Theory]
    [InlineData("tag")]
    [InlineData("weak tag")]
    [InlineData("*")]
    public async Task AnswersAnUnchangedAnswerWithoutItsBody(string ifNoneMatch)
    {
        var exchange = Asking();
        var tag = EntityTags.Of(exchange.HttpContext, "7", Query, varies: null);
        exchange.WithHeader("If-None-Match", ifNoneMatch switch
        {
            "tag" => $"\"other\", {tag}",
            "weak tag" => $"W/{tag}",
            _ => "*",
        });
        var view = new LoggingView("7");

        await HttpApi.AnswerAsync(exchange.HttpContext, Query, NotAnswering, Reading.Revisioned(view));

        Assert.Equal(304, exchange.Status);
        Assert.Equal("private, no-cache", exchange.CacheControl);
        Assert.Equal("7", exchange.HttpContext.Response.Headers["Revision"]);
        Assert.Equal(tag, exchange.HttpContext.Response.Headers.ETag);
        Assert.Null(exchange.ContentType);
        Assert.Empty(exchange.Body);
    }

    [Fact]
    public async Task AnswersAChangedAnswerInFull()
    {
        var exchange = Asking().WithHeader("If-None-Match", "\"6-1a2b\"");
        var view = new LoggingView("7");

        await HttpApi.AnswerAsync(exchange.HttpContext, Query, FindingBooks, Reading.Revisioned(view));

        Assert.Equal(200, exchange.Status);
        Assert.Equal("[\"Dune\"]\n", exchange.Body);
    }

    // A query that cannot be written down has no tag, but its answer still shows a revision.
    [Fact]
    public async Task AnswersAQueryThatCannotBeSpelledOutWithoutATag()
    {
        var exchange = Asking().WithHeader("If-None-Match", "*");
        var view = new LoggingView("7");
        var query = new WithFunction(() => 1);

        await HttpApi.AnswerAsync(exchange.HttpContext, query, (WithFunction _, CancellationToken _) => Task.FromResult(1), Reading.Revisioned(view));

        Assert.Equal(200, exchange.Status);
        Assert.Equal("private, no-cache", exchange.CacheControl);
        Assert.Equal("7", exchange.HttpContext.Response.Headers["Revision"]);
        Assert.False(exchange.HttpContext.Response.Headers.ContainsKey("ETag"));
    }

    [Fact]
    public async Task TagsWhatTheAnswerVariesWith()
    {
        var english = Asking().WithHeader("Accept-Language", "en");
        var german = Asking().WithHeader("Accept-Language", "de");
        var reading = Reading.Revisioned(new LoggingView("7")).Varying(httpContext => httpContext.Request.Headers.AcceptLanguage.ToString());

        await HttpApi.AnswerAsync(english.HttpContext, Query, FindingBooks, reading);
        await HttpApi.AnswerAsync(german.HttpContext, Query, FindingBooks, reading);

        Assert.Equal(EntityTags.Of(english.HttpContext, "7", Query, _ => "en"), english.HttpContext.Response.Headers.ETag);
        Assert.NotEqual(english.HttpContext.Response.Headers.ETag, german.HttpContext.Response.Headers.ETag);
    }

    // What the answer varies with is a function of the application, whose failure is answered as
    // every other one.
    [Fact]
    public async Task AnswersAFailureOfWhatTheAnswerVariesWith()
    {
        var exchange = Asking();
        var reading = Reading.Revisioned(new LoggingView("7")).Varying(_ => throw new InvalidOperationException("The language is unknown."));

        await HttpApi.AnswerAsync(exchange.HttpContext, Query, FindingBooks, reading);

        Assert.Equal(500, exchange.Status);
        Assert.Equal("no-store", exchange.CacheControl);
        Assert.False(exchange.HttpContext.Response.Headers.ContainsKey("Revision"));
        Assert.Equal(100, Assert.Single(exchange.Logs).Id.Id);
    }

    // The revision is read once, after waiting, and before the answer, so if the projection moves on
    // in between, the answer may be newer than its tag, which can only understate it then.
    [Fact]
    public async Task WaitsThenReadsTheRevisionThenAnswers()
    {
        var exchange = Asking().WithHeader("Wait-For-Revision", "8");
        var view = new LoggingView("8");

        await HttpApi.AnswerAsync(exchange.HttpContext, Query, (FindBooks query, CancellationToken _) =>
        {
            view.Log.Add("answer");

            return Task.FromResult(0);
        }, Reading.Revisioned(view));

        Assert.Equal(["wait for 8", "revision", "answer"], view.Log);
        Assert.Equal("8", exchange.HttpContext.Response.Headers["Revision"]);
    }

    // An awaiting reading waits as well, but tags nothing, so it answers as a query without a
    // reading does, without reading the revision.
    [Fact]
    public async Task AnswersAnAwaitingReadingWithoutItsRevision()
    {
        var exchange = Asking().WithHeader("Wait-For-Revision", "8").WithHeader("If-None-Match", "*");
        var view = new LoggingView("8");

        await HttpApi.AnswerAsync(exchange.HttpContext, Query, FindingBooks, Reading.Awaiting(view));

        Assert.Equal(["wait for 8"], view.Log);
        Assert.Equal(200, exchange.Status);
        Assert.Equal("no-store", exchange.CacheControl);
        Assert.False(exchange.HttpContext.Response.Headers.ContainsKey("Revision"));
        Assert.False(exchange.HttpContext.Response.Headers.ContainsKey("ETag"));
    }

    [Fact]
    public async Task AnswersAValueThatIsNotARevision()
    {
        var exchange = Asking().WithHeader("Wait-For-Revision", "abc");
        var view = new LoggingView("8");

        await HttpApi.AnswerAsync(exchange.HttpContext, Query, FindingBooks, Reading.Revisioned(view));

        Assert.Equal(400, exchange.Status);
        Assert.Equal("The value 'abc' is not a revision, since a revision is a decimal number from 0 to 9223372036854775807.", exchange.Message);
        Assert.Empty(view.Log);
    }

    [Fact]
    public async Task AnswersAFailureOfReadingTheRevision()
    {
        var exchange = Asking();
        var view = new LoggingView("8", revisionFailure: new TransientException("The database is down."));

        await HttpApi.AnswerAsync(exchange.HttpContext, Query, NotAnswering, Reading.Revisioned(view));

        Assert.Equal(503, exchange.Status);
        Assert.False(exchange.HttpContext.Response.Headers.ContainsKey("Revision"));
    }

    // A result that cannot be encoded is answered with 500, and without the revision of an answer
    // that never came.
    [Fact]
    public async Task AnswersAResultThatCannotBeEncodedWithoutTheRevision()
    {
        var exchange = Asking();
        var view = new LoggingView("8");

        await HttpApi.AnswerAsync(exchange.HttpContext, Query, (FindBooks _, CancellationToken _) => Task.FromResult(double.NaN), Reading.Revisioned(view));

        Assert.Equal(500, exchange.Status);
        Assert.Equal("no-store", exchange.CacheControl);
        Assert.False(exchange.HttpContext.Response.Headers.ContainsKey("Revision"));
        Assert.False(exchange.HttpContext.Response.Headers.ContainsKey("ETag"));
    }

    // An asynchronous sequence is refused as the result, as RespondResultAsync refuses it.
    [Fact]
    public async Task AnswersAnAsynchronousSequenceWithAnInternalFailure()
    {
        var exchange = Asking();

        await HttpApi.AnswerAsync(exchange.HttpContext, Query, (FindBooks _, CancellationToken _) => Task.FromResult(AsyncEnumerable.Range(1, 3)));

        Assert.Equal(500, exchange.Status);
        Assert.Equal("The result must not be an asynchronous sequence, which cannot be encoded; collect it before answering with it, for example with ToListAsync.", Assert.Single(exchange.Logs).Exception?.Message);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesNull()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.AnswerAsync(null!, Query, FindingBooks));
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.AnswerAsync(Asking().HttpContext, Query, (Func<FindBooks, CancellationToken, Task<int>>)null!));
    }

    private static Task<IReadOnlyList<string>> FindingBooks(FindBooks query, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([query.Title]);

    private static Exchange Asking() => new("QUERY", "/books", services => services.AddPublicHttpApi());

    private sealed record FindBooks(string Title);

    private sealed record WithFunction(Func<int> Function);

    // A view at a fixed revision, which reached every revision that it is asked for, and logs what
    // it is asked.
    private sealed class LoggingView(string? currentRevision, Exception? revisionFailure = null) : IRevisioned
    {
        public List<string> Log { get; } = [];

        public Task<string?> GetRevisionAsync(CancellationToken cancellationToken = default)
        {
            Log.Add("revision");

            return revisionFailure is null ? Task.FromResult(currentRevision) : Task.FromException<string?>(revisionFailure);
        }

        public Task WaitForAsync(string? revision, CancellationToken cancellationToken = default)
        {
            Log.Add($"wait for {revision}");

            return Task.CompletedTask;
        }
    }
}
