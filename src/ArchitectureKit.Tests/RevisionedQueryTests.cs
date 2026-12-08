using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Xunit;
using static ArchitectureKit.Tests.QueryRoutes;
using static ArchitectureKit.Tests.TestRequests;

namespace ArchitectureKit.Tests;

// The answers of query routes that read their view at a revision: a revisioned one (R), which
// answers with the revision and a tag, and an awaiting one (A), which only waits, as in every other
// language of the kit.
public class RevisionedQueryTests
{
    private const string NotARevisionText = "The value 'soon' is not a revision, since a revision is a decimal number from 0 to 9223372036854775807.";

    private static readonly string[] ThreeNotes = ["first", "second", "third"];

    public static TheoryData<string> WaitingKinds => ["R", "A"];

    [Fact]
    public async Task AnswersWithTheRevisionOfTheViewAndATag()
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Listing(view), Reading.Revisioned(view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: AsGolo);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonOf(application, ThreeNotes), await BodyOf(response));
        Assert.Equal("3", HeaderOf(response, "Revision"));
        Assert.Matches("^\"3-[0-9a-f]+\"$", HeaderOf(response, "ETag"));
        Assert.Equal("private, no-cache", CacheControlOf(response));
    }

    // An awaiting route waits as a revisioned one does, but answers without the revision and
    // without a tag, since its answer depends on more than the view.
    [Theory]
    [MemberData(nameof(WaitingKinds))]
    public async Task WaitsForTheRevisionThatTheCallerNames(string kind)
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Listing(view), ReadingOf(kind, view)));

        var answering = SendAsync(application, "QUERY", "/notes", headers: [AsGolo, ("Wait-For-Revision", "4")]);
        await Task.Delay(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);
        Assert.False(answering.IsCompleted);

        Take(view, "4", "fourth");
        using var response = await answering;

        Assert.Equal(JsonOf(application, new[] { "first", "second", "third", "fourth" }), await BodyOf(response));
        AssertTaggedIf(kind == "R", response, "4");
    }

    [Theory]
    [MemberData(nameof(WaitingKinds))]
    public async Task AnswersWhenTheWaitRunsOut(string kind)
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Listing(view), WaitingReading(kind, view, TimeSpan.FromMilliseconds(50))));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: [AsGolo, ("Wait-For-Revision", "99")]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonOf(application, ThreeNotes), await BodyOf(response));
        AssertTaggedIf(kind == "R", response, "3");
    }

    // A wait of zero answers at once, rather than with the default wait of five seconds.
    [Theory]
    [MemberData(nameof(WaitingKinds))]
    public async Task AnswersAtOnceWithAWaitOfZero(string kind)
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Listing(view), WaitingReading(kind, view, TimeSpan.Zero)));

        var stopwatch = Stopwatch.StartNew();
        using var response = await SendAsync(application, "QUERY", "/notes", headers: [AsGolo, ("Wait-For-Revision", "99")]);

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(4), $"The answer took {stopwatch.Elapsed}.");
        Assert.Equal(JsonOf(application, ThreeNotes), await BodyOf(response));
        AssertTaggedIf(kind == "R", response, "3");
    }

    [Theory]
    [MemberData(nameof(WaitingKinds))]
    public async Task AnswersAValueThatIsNotARevision(string kind)
    {
        var view = new SpyView("3");
        var answers = 0;
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, (ListNotes _, CancellationToken _) =>
        {
            answers++;

            return Task.FromResult(0);
        }, ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: [AsGolo, ("Wait-For-Revision", "soon")]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(MessageOf(application, NotARevisionText), await BodyOf(response));
        Assert.Equal(0, answers);
        Assert.Empty(view.Log);
        Assert.Empty(Logs(application));
    }

    // Neither a missing value nor an empty one names a revision, so the route does not wait.
    [Theory]
    [InlineData("R", null)]
    [InlineData("R", "")]
    [InlineData("A", null)]
    [InlineData("A", "")]
    public async Task WaitsForNothingWithoutARevision(string kind, string? waitForRevision)
    {
        var view = new SpyView("3");
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Answering(1), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: waitForRevision is null ? [AsGolo] : [AsGolo, ("Wait-For-Revision", waitForRevision)]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(view.Log, entry => entry.StartsWith("wait for", StringComparison.Ordinal));
    }

    // The user comes before the wait, so that a caller who is not allowed in does not wait.
    [Theory]
    [MemberData(nameof(WaitingKinds))]
    public async Task DeterminesTheUserBeforeWaiting(string kind)
    {
        var view = new SpyView("3");
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Answering(1), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: ("Wait-For-Revision", "99"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(view.Log);
    }

    // A caller who knows the answer is told so, without its body, and without asking the query.
    [Fact]
    public async Task AnswersAnUnchangedAnswerWithoutItsBody()
    {
        var view = NoteView();
        var answers = 0;
        var listing = Listing(view);
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, (ListNotes query, CancellationToken cancellationToken) =>
        {
            answers++;

            return listing(query, cancellationToken);
        }, Reading.Revisioned(view)));
        var tag = await TagOfAsync(application, "/notes");

        using var response = await SendAsync(application, "QUERY", "/notes", headers: [AsGolo, ("If-None-Match", tag)]);

        Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
        Assert.Empty(await BodyOf(response));
        Assert.Null(response.Content.Headers.ContentType);
        Assert.Equal(tag, HeaderOf(response, "ETag"));
        Assert.Equal("3", HeaderOf(response, "Revision"));
        Assert.Equal("private, no-cache", CacheControlOf(response));
        Assert.Equal(1, answers);
    }

    [Fact]
    public async Task AnswersAChangedAnswerWithANewTag()
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Listing(view), Reading.Revisioned(view)));
        var tag = await TagOfAsync(application, "/notes");

        Take(view, "4", "fourth");
        using var response = await SendAsync(application, "QUERY", "/notes", headers: [AsGolo, ("If-None-Match", tag)]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonOf(application, new[] { "first", "second", "third", "fourth" }), await BodyOf(response));
        Assert.Equal("4", HeaderOf(response, "Revision"));
        Assert.NotEqual(tag, HeaderOf(response, "ETag"));
    }

    [Fact]
    public async Task TagsTheAnswersOfOtherPathsApart()
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints =>
        {
            endpoints.MapQuery("/notes", ToListNotes, Listing(view), Reading.Revisioned(view));
            endpoints.MapQuery("/other", ToListNotes, Listing(view), Reading.Revisioned(view));
        });
        var tag = await TagOfAsync(application, "/notes");

        using var response = await SendAsync(application, "QUERY", "/other", headers: [AsGolo, ("If-None-Match", tag)]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(tag, HeaderOf(response, "ETag"));
    }

    [Fact]
    public async Task TagsTheAnswersOfOtherParametersApart()
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Listing(view), Reading.Revisioned(view)));
        var tag = await TagOfAsync(application, "/notes?limit=1");

        using var otherParameters = await SendAsync(application, "QUERY", "/notes?limit=2", headers: [AsGolo, ("If-None-Match", tag)]);
        using var sameParameters = await SendAsync(application, "QUERY", "/notes?limit=1", headers: [AsGolo, ("If-None-Match", tag)]);

        Assert.Equal(HttpStatusCode.OK, otherParameters.StatusCode);
        Assert.NotEqual(tag, HeaderOf(otherParameters, "ETag"));
        Assert.Equal(HttpStatusCode.NotModified, sameParameters.StatusCode);
    }

    // A view that has seen nothing has no revision to tag an answer with, so its answer may not be
    // kept, and nothing that a caller sends matches it.
    [Theory]
    [InlineData(null)]
    [InlineData("*")]
    public async Task AnswersForAViewThatHasSeenNothingWithoutARevision(string? ifNoneMatch)
    {
        var view = new InMemoryView<string, Note>(note => note.Id);
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Listing(view), Reading.Revisioned(view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: ifNoneMatch is null ? [AsGolo] : [AsGolo, ("If-None-Match", ifNoneMatch)]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonOf(application, Array.Empty<string>()), await BodyOf(response));
        AssertTaggedIf(false, response, null);
    }

    [Theory]
    [MemberData(nameof(WaitingKinds))]
    public async Task AnswersAFailingAnswerWithoutARevision(string kind)
    {
        var view = new SpyView("3");
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", ToListNotes, (ListNotes _, CancellationToken _) => Task.FromException<int>(new DomainException("There is nothing to count.")), ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: AsGolo);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(MessageOf(application, "There is nothing to count."), await BodyOf(response));
        AssertTaggedIf(false, response, null);
    }

    public static TheoryData<string, int, string, int> FailuresOfReadingTheRevision => new()
    {
        { "without a status", 500, InternalText, 100 },
        { "transient", 503, InternalText, 100 },
        { "not found", 404, "The revisions are elsewhere.", 0 },
    };

    // A failure of reading the revision is answered as any other failure, and the query is not
    // answered.
    [Theory]
    [MemberData(nameof(FailuresOfReadingTheRevision))]
    public async Task AnswersAFailureOfReadingTheRevision(string failure, int status, string message, int logId)
    {
        Exception exception = failure switch
        {
            "transient" => new TransientException("The revisions are unreachable."),
            "not found" => new NotFoundException("The revisions are elsewhere."),
            _ => new InvalidOperationException("The revisions are gone."),
        };
        var view = new SpyView("3", revisionFailure: exception);
        var answers = 0;
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, (ListNotes _, CancellationToken _) =>
        {
            answers++;

            return Task.FromResult(0);
        }, Reading.Revisioned(view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: AsGolo);

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(MessageOf(application, message), await BodyOf(response));
        AssertTaggedIf(false, response, null);
        Assert.Equal(0, answers);
        Assert.Equal(logId == 0 ? [] : [logId], Logs(application).Select(log => log.Id.Id));
    }

    // The revision is read, and the query answered, with the token of the request, so that both
    // stop once the caller has gone away.
    [Theory]
    [MemberData(nameof(WaitingKinds))]
    public async Task ReadsWithTheTokenOfTheRequest(string kind)
    {
        var view = new SpyView("3");
        var requestToken = CancellationToken.None;
        var answerToken = CancellationToken.None;
        Func<HttpContext, NoBody, string, ListNotes> toQuery = (httpContext, _, user) =>
        {
            requestToken = httpContext.RequestAborted;

            return new ListNotes(10, user);
        };
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", toQuery, (ListNotes _, CancellationToken cancellationToken) =>
        {
            answerToken = cancellationToken;

            return Task.FromResult(0);
        }, ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: AsGolo);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(requestToken, answerToken);
        Assert.Equal(kind == "R" ? [requestToken] : [], view.Tokens);
    }

    [Fact]
    public async Task TagsAlikeWhatVariesWithNothing()
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Listing(view), Reading.Revisioned(view).Varying(_ => "")));
        var tag = await TagOfAsync(application, "/notes");

        using var response = await SendAsync(application, "QUERY", "/notes", headers: [AsGolo, ("If-None-Match", tag)]);

        Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
    }

    // The values of If-None-Match, with {tag} for the tag of the answer. A value that holds the tag
    // matches, weak or strong, in a list or on a line of its own, and so does a star. A tag inside
    // the quotes of another one, or without its quotes, does not.
    public static TheoryData<string[], bool> ValuesOfIfNoneMatch => new()
    {
        { ["{tag}"], true },
        { ["W/{tag}"], true },
        { ["\"other\", {tag}, \"third\""], true },
        { ["\"other\",{tag}"], true },
        { ["\"other\",\t{tag}"], true },
        { ["W/\"other\", W/{tag}"], true },
        { ["\"other\"", "{tag}"], true },
        { ["\"a,b\", {tag}"], true },
        { ["*"], true },
        { ["\"other\""], false },
        { ["W/\"other\""], false },
        { ["\"other\", W/\"third\""], false },
        { ["\"a,*,b\""], false },
        { ["{tag without its opening quote}"], false },
        { ["{tag without its closing quote}"], false },
    };

    [Theory]
    [MemberData(nameof(ValuesOfIfNoneMatch))]
    public async Task ComparesTheTagWithIfNoneMatch(string[] ifNoneMatch, bool isHeld)
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Listing(view), Reading.Revisioned(view)));
        var tag = await TagOfAsync(application, "/notes");

        using var response = await SendAsync(application, "QUERY", "/notes", headers: [AsGolo, .. IfNoneMatch(ifNoneMatch, tag)]);

        Assert.Equal(isHeld ? HttpStatusCode.NotModified : HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(tag, HeaderOf(response, "ETag"));
    }

    // The tag is taken over the query, rather than over the body, so a body that says the same in
    // other words, as the options of the application read it, asks for the same answer.
    [Theory]
    [InlineData("""{"texts":["one","two"]}""", new[] { "{tag}" }, true)]
    [InlineData("""{"texts":["one","two"]}""", new[] { "W/{tag}" }, true)]
    [InlineData("""{"texts":["one","two"]}""", new[] { "\"other\", {tag}" }, true)]
    [InlineData("""{"texts":["one","two"]}""", new[] { "\"other\"", "{tag}" }, true)]
    [InlineData("""{"texts":["one","two"]}""", new[] { "*" }, true)]
    [InlineData("""{ "texts" : [ "one", "two" ] }""", new[] { "{tag}" }, true)]
    [InlineData("""{"Texts":["one","two"]}""", new[] { "{tag}" }, true)]
    [InlineData("""{"texts":["one","two"]}""", new string[0], false)]
    [InlineData("""{"texts":["one","two"]}""", new[] { "\"other\"" }, false)]
    [InlineData("""{"texts":["one","two"]}""", new[] { "W/\"other\", \"third\"" }, false)]
    public async Task ComparesTheTagOfAQueryWithABody(string body, string[] ifNoneMatch, bool isHeld)
    {
        var view = new SpyView("4");
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/texts", (HttpContext _, TextsRequest request, string user) => new CountTexts(request.Texts, user), (CountTexts query, CancellationToken _) => Task.FromResult(query.Texts.Count), Reading.Revisioned(view)));
        var tag = await TagOfAsync(application, "/texts", """{"texts":["one","two"]}""");

        using var response = await SendAsync(application, "QUERY", "/texts", body, [AsGolo, .. IfNoneMatch(ifNoneMatch, tag)]);

        Assert.Equal(isHeld ? HttpStatusCode.NotModified : HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(isHeld ? "" : JsonOf(application, 2), await BodyOf(response));
        Assert.Equal(tag, HeaderOf(response, "ETag"));
        Assert.Equal("4", HeaderOf(response, "Revision"));
        Assert.Equal("private, no-cache", CacheControlOf(response));
    }

    [Fact]
    public async Task TagsTheAnswersOfOtherBodiesApart()
    {
        var view = new SpyView("4");
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/texts", (HttpContext _, TextsRequest request, string user) => new CountTexts(request.Texts, user), (CountTexts query, CancellationToken _) => Task.FromResult(query.Texts.Count), Reading.Revisioned(view)));
        var tag = await TagOfAsync(application, "/texts", """{"texts":["one","two"]}""");

        using var response = await SendAsync(application, "QUERY", "/texts", """{"texts":["one"]}""", [AsGolo, ("If-None-Match", tag)]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonOf(application, 1), await BodyOf(response));
        Assert.NotEqual(tag, HeaderOf(response, "ETag"));
    }

    // The function that turns the request into a query puts the user into it, so every caller has
    // tags of their own, and gets their own answer for the tag of another, and a caller who may not
    // ask is refused before any tag is compared.
    [Fact]
    public async Task TagsTheAnswersOfCallersApart()
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", ToListNotesUnlessMallory, (ListNotes query, CancellationToken _) => Task.FromResult<IReadOnlyList<string>>([$"{query.User}'s list"]), Reading.Revisioned(view)));
        var tagOfAlice = await TagOfAsync(application, "/notes", user: "alice");

        using var bob = await SendAsync(application, "QUERY", "/notes", headers: [(UserHeader, "bob"), ("If-None-Match", tagOfAlice)]);
        using var alice = await SendAsync(application, "QUERY", "/notes", headers: [(UserHeader, "alice"), ("If-None-Match", tagOfAlice)]);
        using var mallory = await SendAsync(application, "QUERY", "/notes", headers: [(UserHeader, "mallory"), ("If-None-Match", tagOfAlice)]);

        Assert.Equal(HttpStatusCode.OK, bob.StatusCode);
        Assert.Equal(JsonOf(application, new[] { "bob's list" }), await BodyOf(bob));
        Assert.NotEqual(tagOfAlice, HeaderOf(bob, "ETag"));
        Assert.Equal("private, no-cache", CacheControlOf(bob));
        Assert.Equal(HttpStatusCode.NotModified, alice.StatusCode);
        Assert.Equal("private, no-cache", CacheControlOf(alice));
        Assert.Equal(HttpStatusCode.Forbidden, mallory.StatusCode);
        Assert.Equal(MessageOf(application, "Mallory may not list notes."), await BodyOf(mallory));
    }

    [Fact]
    public async Task RefusesACallerWhoMayNotAskBeforeWaiting()
    {
        var view = new SpyView("3");
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotesUnlessMallory, Answering(1), Reading.Revisioned(view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: [(UserHeader, "mallory"), ("Wait-For-Revision", "99")]);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(view.Log);
    }

    // A query that cannot be spelled out cannot be tagged, so its answer carries the revision
    // alone, and nothing that a caller sends matches it.
    [Theory]
    [InlineData(null)]
    [InlineData("*")]
    public async Task AnswersAQueryThatCannotBeSpelledOutWithoutATag(string? ifNoneMatch)
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", (HttpContext _, NoBody _, string _) => new FilterNotes(_ => true), (FilterNotes _, CancellationToken _) => Task.FromResult(1), Reading.Revisioned(view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: ifNoneMatch is null ? [AsGolo] : [AsGolo, ("If-None-Match", ifNoneMatch)]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(HeaderOf(response, "ETag"));
        Assert.Equal("3", HeaderOf(response, "Revision"));
        Assert.Equal("private, no-cache", CacheControlOf(response));
    }

    // An answer that depends on more than the revision, such as on the day, names it, so that the
    // tag changes with it.
    [Fact]
    public async Task TagsWhatTheAnswerVariesWith()
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints =>
            endpoints.MapQuery("/notes", ToListNotes, Listing(view), Reading.Revisioned(view).Varying(httpContext => httpContext.Request.Headers["X-Day"].ToString())));
        var tag = await TagOfAsync(application, "/notes", day: "2026-12-07");

        using var sameDay = await SendAsync(application, "QUERY", "/notes", headers: [AsGolo, ("X-Day", "2026-12-07"), ("If-None-Match", tag)]);
        using var nextDay = await SendAsync(application, "QUERY", "/notes", headers: [AsGolo, ("X-Day", "2026-12-08"), ("If-None-Match", tag)]);

        Assert.Equal(HttpStatusCode.NotModified, sameDay.StatusCode);
        Assert.Equal(HttpStatusCode.OK, nextDay.StatusCode);
        Assert.NotEqual(tag, HeaderOf(nextDay, "ETag"));
        Assert.Equal("private, no-cache", CacheControlOf(nextDay));
    }

    // An awaiting route tags nothing, so nothing that a caller sends matches its answer.
    [Theory]
    [InlineData("*")]
    [InlineData("\"3\"")]
    [InlineData("W/\"3\"")]
    public async Task AnswersAnAwaitingQueryInFullWhateverTheCallerKnows(string ifNoneMatch)
    {
        var view = NoteView();
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Listing(view), Reading.Awaiting(view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: [AsGolo, ("If-None-Match", ifNoneMatch)]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonOf(application, ThreeNotes), await BodyOf(response));
        AssertTaggedIf(false, response, null);
    }

    [Fact]
    public async Task NeverReadsTheRevisionForAnAwaitingQuery()
    {
        var view = new SpyView("3", revisionFailure: new InvalidOperationException("The revisions are gone."));
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, Answering(1), Reading.Awaiting(view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: [AsGolo, ("Wait-For-Revision", "3")]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["wait for 3"], view.Log);
    }

    public static TheoryData<string, string> AnswersThatNoCacheMayKeep => new()
    {
        { "Q", "succeeded" },
        { "Q", "failed" },
        { "Q", "failed internally" },
        { "Q", "caller unknown" },
        { "R", "seen nothing" },
        { "R", "failed" },
        { "R", "failed internally" },
        { "R", "waited for a value that is not a revision" },
        { "R", "caller unknown" },
        { "A", "succeeded" },
        { "A", "asked about a tag" },
        { "A", "failed" },
    };

    // Only the answer of a revisioned route that succeeded may be kept, since only it carries a
    // revision and a tag to check it with.
    [Theory]
    [MemberData(nameof(AnswersThatNoCacheMayKeep))]
    public async Task AnswersSoThatNoCacheKeepsTheAnswer(string kind, string answer)
    {
        var view = answer == "seen nothing" ? new InMemoryView<string, Note>(note => note.Id) : NoteView();
        var answering = answer switch
        {
            "failed" => (_, _) => Task.FromException<IReadOnlyList<string>>(new DomainException("There is nothing to list.")),
            "failed internally" => (_, _) => Task.FromException<IReadOnlyList<string>>(new InvalidOperationException("The index is gone.")),
            _ => Listing(view),
        };
        (string Name, string Value)[] headers = answer switch
        {
            "caller unknown" => [],
            "waited for a value that is not a revision" => [AsGolo, ("Wait-For-Revision", "soon")],
            "asked about a tag" => [AsGolo, ("If-None-Match", "*")],
            _ => [AsGolo],
        };
        await using var application = await StartAsync(endpoints => endpoints.MapQuery("/notes", ToListNotes, answering, ReadingOf(kind, view)));

        using var response = await SendAsync(application, "QUERY", "/notes", headers: headers);

        Assert.Equal("no-store", CacheControlOf(response));
        Assert.Null(HeaderOf(response, "Revision"));
        Assert.Null(HeaderOf(response, "ETag"));
    }

    // Lets everyone list notes apart from Mallory.
    private static readonly Func<HttpContext, NoBody, string, ListNotes> ToListNotesUnlessMallory = (httpContext, body, user) =>
        user == "mallory" ? throw new ForbiddenException("Mallory may not list notes.") : ToListNotes(httpContext, body, user);

    private static Reading WaitingReading(string kind, IRevisioned view, TimeSpan wait) =>
        kind == "R" ? Reading.Revisioned(view, wait) : Reading.Awaiting(view, wait);

    // Asks a revisioned route once, and returns the tag of its answer.
    private static async Task<string> TagOfAsync(WebApplication application, string path, string? body = null, string user = "golo", string day = "")
    {
        using var response = await SendAsync(application, "QUERY", path, body, [(UserHeader, user), ("X-Day", day)]);

        return HeaderOf(response, "ETag") ?? throw new InvalidOperationException("The answer carries no tag.");
    }

    // The values of If-None-Match, as the header lines of a request, with the tag put in for its
    // placeholders.
    private static (string Name, string Value)[] IfNoneMatch(string[] values, string tag) =>
        values
            .Select(value => ("If-None-Match", value
                .Replace("{tag without its opening quote}", tag[1..], StringComparison.Ordinal)
                .Replace("{tag without its closing quote}", tag[..^1], StringComparison.Ordinal)
                .Replace("{tag}", tag, StringComparison.Ordinal)))
            .ToArray();

    // Checks that an answer is tagged with the revision, and may be kept, or that it is neither.
    private static void AssertTaggedIf(bool isTagged, System.Net.Http.HttpResponseMessage response, string? revision)
    {
        if (isTagged)
        {
            Assert.Equal(revision, HeaderOf(response, "Revision"));
            Assert.NotNull(HeaderOf(response, "ETag"));
            Assert.Equal("private, no-cache", CacheControlOf(response));

            return;
        }

        Assert.Null(HeaderOf(response, "Revision"));
        Assert.Null(HeaderOf(response, "ETag"));
        Assert.Equal("no-store", CacheControlOf(response));
    }

    public sealed record TextsRequest(IReadOnlyList<string> Texts);

    public sealed record CountTexts(IReadOnlyList<string> Texts, string User);

    public sealed record FilterNotes(Func<Note, bool> Matches);
}
