using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Http;
using Xunit;
using static ArchitectureKit.Tests.QueryRoutes;
using static ArchitectureKit.Tests.TestRequests;

namespace ArchitectureKit.Tests;

// The answers of query routes whose callers name a range of events, which may be empty, or name it
// with IDs that are no revisions.
public class QueryRangeTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private const string NotARevisionText = "The value 'abc' is not a revision, since a revision is a decimal number from 0 to 9223372036854775807.";

    // Turns ?after and ?before into the bounds of a read.
    private static readonly Func<HttpContext, NoBody, string, ReadEvents> ToReadEvents = (httpContext, _, _) =>
        new ReadEvents(httpContext.Request.Query["after"].ToString(), httpContext.Request.Query["before"].ToString());

    // The database is never reached, which the read would fail with otherwise, since the range is
    // refused before it is asked.
    [Theory]
    [InlineData("?before=0", "The range is empty, since no event can lie before '0'.")]
    [InlineData("?after=0&before=1", "The range is empty, since no event can lie after '0' and before '1'.")]
    [InlineData("?after=2&before=1", "The range is empty, since no event can lie after '2' and before '1'.")]
    public async Task AnswersAnEmptyRangeWithoutAskingTheDatabase(string parameters, string message)
    {
        var store = new Store(new UnreachableDatabase().CreateClient(), Source);
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/events", ToReadEvents, Reading(store, "/notes")));

        using var response = await SendAsync(application, "QUERY", $"/events{parameters}", headers: AsGolo);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(MessageOf(application, message), await BodyOf(response));
        Assert.Empty(Logs(application));
    }

    // A range that has room for an event is read, even if no event lies in it yet.
    [Theory]
    [InlineData("?after=0&before=2")]
    [InlineData("?after=0")]
    public async Task AnswersARangeWithoutEvents(string parameters)
    {
        var store = new Store(database.Client, Source);
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/events", ToReadEvents, Reading(store, UniqueNames.Subject("query-range"))));

        using var response = await SendAsync(application, "QUERY", $"/events{parameters}", headers: AsGolo);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonOf(application, Array.Empty<string>()), await BodyOf(response));
    }

    // An empty range that the function which turns the request into a query finds is answered as
    // it is, rather than as any other mistake of the request.
    [Fact]
    public async Task AnswersAnEmptyRangeOfTheFunctionThatTurnsTheRequestIntoAQuery()
    {
        Func<HttpContext, NoBody, string, ReadEvents> toQuery = (httpContext, body, user) =>
        {
            var query = ToReadEvents(httpContext, body, user);
            OptionsOf(query).Check();

            return query;
        };
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/events", toQuery, (ReadEvents _, CancellationToken _) => Task.FromResult(0)));

        using var response = await SendAsync(application, "QUERY", "/events?after=2&before=1", headers: AsGolo);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(MessageOf(application, "The range is empty, since no event can lie after '2' and before '1'."), await BodyOf(response));
    }

    public static TheoryData<string> WaysOfFindingThatAnIdIsNotARevision =>
    [
        "reading",
        "reading for a revisioned route",
        "comparing",
        "waiting for a view",
    ];

    // However the answer finds that an ID which the caller named is no revision, it is a mistake
    // of the request, and not logged.
    [Theory]
    [MemberData(nameof(WaysOfFindingThatAnIdIsNotARevision))]
    public async Task AnswersAnIdThatIsNotARevision(string way)
    {
        var store = new Store(new UnreachableDatabase().CreateClient(), Source);
        var view = NoteView();
        var reading = Reading(store, "/notes");
        Func<ReadEvents, CancellationToken, Task<IReadOnlyList<string>>> answer = way switch
        {
            "comparing" => (query, _) => Task.FromResult<IReadOnlyList<string>>([Revision.Compare(query.After, "1").ToString(System.Globalization.CultureInfo.InvariantCulture)]),
            "waiting for a view" => async (query, cancellationToken) =>
            {
                await view.WaitForAsync(query.After, cancellationToken);

                return [];
            }
            ,
            _ => reading,
        };
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/events", ToReadEvents, answer, way == "reading for a revisioned route" ? ArchitectureKit.AspNetCore.Reading.Revisioned(view) : null));

        using var response = await SendAsync(application, "QUERY", "/events?after=abc", headers: AsGolo);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(MessageOf(application, NotARevisionText), await BodyOf(response));
        Assert.Empty(Logs(application));
    }

    // An empty range, or an ID that is no revision, that the application wraps as permanent is a
    // failure of the application, which no caller can mend.
    [Theory]
    [InlineData("empty range")]
    [InlineData("not a revision")]
    public async Task AnswersAWrappedFailureOfTheAnswerAsAnInternalFailure(string failure)
    {
        Exception inner = failure == "empty range" ? new EmptyRangeException() : new NotARevisionException("abc");
        var exception = new PermanentException("The view holds a broken range.", inner);
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/events", ToReadEvents, (ReadEvents _, CancellationToken _) => Task.FromException<int>(exception)));

        using var response = await SendAsync(application, "QUERY", "/events", headers: AsGolo);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(MessageOf(application, InternalText), await BodyOf(response));
        var log = Assert.Single(Logs(application));
        Assert.Equal(100, log.Id.Id);
        Assert.Same(exception, log.Exception);
    }

    // A handler of its own learns the failure from AskAsync, with the status that it stands for.
    [Theory]
    [InlineData("?after=2&before=1", typeof(EmptyRangeException))]
    [InlineData("?after=abc", typeof(NotARevisionException))]
    public async Task FailsToAskWithAMistakeOfTheRequest(string parameters, Type exceptionType)
    {
        var store = new Store(new UnreachableDatabase().CreateClient(), Source);
        var exchange = new Exchange("QUERY", "/events", services => services.AddPublicHttpApi());
        exchange.HttpContext.Request.QueryString = new QueryString(parameters);

        var exception = await Assert.ThrowsAnyAsync<Exception>(() =>
            HttpApi.AskAsync(exchange.HttpContext, (HttpContext httpContext, NoBody body, NoUser _) => ToReadEvents(httpContext, body, "anyone"), Reading(store, "/notes")));

        Assert.IsType(exceptionType, exception);
        Assert.Equal(400, HttpApi.StatusFor(exception));
    }

    // Reads the IDs of the events below the subject, in the range of the query.
    private static Func<ReadEvents, CancellationToken, Task<IReadOnlyList<string>>> Reading(Store store, string subject) =>
        async (query, cancellationToken) =>
        {
            var ids = new List<string>();
            await foreach (var @event in store.ReadAsync(Subjects.Tree(subject), OptionsOf(query), cancellationToken))
            {
                ids.Add(@event.Id);
            }

            return ids;
        };

    private static ReadOptions OptionsOf(ReadEvents query) =>
        new()
        {
            LowerBound = query.After.Length == 0 ? null : LowerBound.AfterEvent(query.After),
            UpperBound = query.Before.Length == 0 ? null : UpperBound.BeforeEvent(query.Before),
        };

    public sealed record ReadEvents(string After, string Before);
}
