using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using EventSourcingDb.Types;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;
using static ArchitectureKit.Tests.TestRequests;

namespace ArchitectureKit.Tests;

public class MapCommandAddingTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private const string InternalText = """{"message":"An internal server error occurred."}""" + "\n";

    private const string TaskText = "The fields of the answer to a command must not be a task, which would not be awaited; await it in a function that takes the token of the request, as async (handled, cancellationToken) does.";

    private const string HttpResultText = "The fields of the answer to a command must not be an IResult, which would be encoded rather than executed; for an answer of your own, handle the command with HttpApi.HandleAsync in a handler of your own.";

    private static readonly State<Book> BookState =
        new State<Book>(new Book(null))
            .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader });

    private static readonly Decider<BorrowBook, Book> BorrowBookDecider =
        Decider.For(BookState, (BorrowBook command, Book book) =>
            book.Reader is null
                ? [new BookBorrowed(command.Reader)]
                : throw new DomainException($"The book is already borrowed by {book.Reader}."));

    // Writes nothing, so that the revision of every answer is the empty one, and the fields are
    // all that a test has to look at.
    private static readonly Decider<BorrowBook, Book> NothingToDoDecider =
        Decider.For(BookState, (BorrowBook _, Book _) => []);

    private readonly string _books = UniqueNames.Subject("adding");

    public sealed record Book(string? Reader);

    public sealed record BorrowRequest(string Reader);

    // The preconditions have no field of their own, so that two commands with the same subject and
    // reader are equal.
    public sealed record BorrowBook(string Subject, string Reader) : ICommand
    {
        public IReadOnlyList<Precondition> Preconditions => [Precondition.OnStateRead()];
    }

    public sealed record BookBorrowed(string Reader) : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.http.book-borrowed";
    }

    // A number beyond 2^53 survives as it is, since the answer is not taken apart into doubles.
    [Fact]
    public async Task AnswersWithTheFieldsNextToTheRevision()
    {
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand(
                "POST",
                "/books/{id}/borrow",
                (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader),
                BorrowBookDecider,
                handled => new { id = handled.Command.Subject, count = 9_007_199_254_740_993L }));

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        var written = Assert.Single(await ReadAsync($"{_books}/42"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            $$"""{"revision":"{{written.Id}}","id":"{{_books}}/42","count":9007199254740993}""" + "\n",
            await BodyOf(response));
        Assert.Empty(Logs(application));
    }

    [Fact]
    public async Task AddsTheFieldsAsynchronously()
    {
        CancellationToken? received = null;
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand(
                "POST",
                "/books/{id}/borrow",
                (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader),
                NothingToDoDecider,
                async (handled, cancellationToken) =>
                {
                    received = cancellationToken;
                    await Task.Delay(1, cancellationToken);

                    return new { reader = handled.Command.Reader };
                }));

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal("""{"revision":"","reader":"jane"}""" + "\n", await BodyOf(response));
        Assert.True(received?.CanBeCanceled);
    }

    // The fields are JSON of the application, so they are named as the application names its JSON,
    // while the revision is a key of the kit, which keeps its name.
    [Fact]
    public async Task NamesTheFieldsAsTheApplicationNamesItsJson()
    {
        await using var application = await StartAsync(
            endpoints => endpoints.MapCommand(
                "POST",
                "/books/{id}/borrow",
                (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader),
                NothingToDoDecider,
                handled => new { BorrowedBy = handled.Command.Reader }),
            services => services.ConfigureHttpJsonOptions(options => options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.KebabCaseLower));

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal("""{"revision":"","borrowed-by":"jane"}""" + "\n", await BodyOf(response));
    }

    [Fact]
    public async Task DoesNotAskForTheFieldsWhenTheCommandFails()
    {
        var isAsked = false;
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand(
                "POST",
                "/books/{id}/borrow",
                (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader),
                BorrowBookDecider,
                handled =>
                {
                    isAsked = true;

                    return null;
                }));

        using var first = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");
        isAsked = false;
        using var second = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"john"}""");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
        Assert.False(isAsked);
    }

    [Theory]
    [InlineData("nothing")]
    [InlineData("an empty object")]
    [InlineData("an empty dictionary")]
    [InlineData("a value that encodes to null")]
    public async Task AnswersWithTheRevisionAloneForNoFields(string fields)
    {
        await using var application = await AddingAsync(_ => fields switch
        {
            "nothing" => null,
            "an empty object" => new { },
            "an empty dictionary" => new Dictionary<string, int>(),
            _ => new EncodesToNull(),
        });

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"revision":""}""" + "\n", await BodyOf(response));
        Assert.Empty(Logs(application));
    }

    // Fields that cannot be used are a mistake of the application, which no caller can fix, so they
    // are answered with 500, even if encoding them fails with an exception that has a status of its
    // own, which belongs to the encoding, and not to the request.
    [Theory]
    [InlineData("a revision", "The fields of the answer to a command must not contain a revision, which the kit adds itself.", false)]
    [InlineData("text", "The fields of the answer to a command must be a JSON object, not \"just text\".", false)]
    [InlineData("an empty list", "The fields of the answer to a command must be a JSON object, not [].", false)]
    [InlineData("a callback", "The fields of the answer to a command could not be encoded.", true)]
    [InlineData("not a number", "The fields of the answer to a command could not be encoded.", true)]
    [InlineData("a value whose encoding fails with a status", "The fields of the answer to a command could not be encoded.", true)]
    [InlineData("a value whose encoding fails", "The fields of the answer to a command could not be encoded.", true)]
    [InlineData("a value that encodes to no JSON", "The fields of the answer to a command could not be encoded.", true)]
    public async Task AnswersFieldsThatCannotBeUsedWith500(string fields, string reason, bool hasInnerException)
    {
        await using var application = await AddingAsync(_ => fields switch
        {
            "a revision" => new { revision = "mine" },
            "text" => "just text",
            "an empty list" => Array.Empty<string>(),
            "a callback" => new { callback = (Action)(() => { }) },
            "not a number" => new { score = double.NaN },
            "a value whose encoding fails with a status" => new FailsToEncode(new NotFoundException("The cover is unknown.")),
            "a value that encodes to no JSON" => new EncodesToNoJson(),
            _ => new FailsToEncode(new InvalidOperationException("The cover cannot be encoded.")),
        });

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(InternalText, await BodyOf(response));

        var entry = Assert.Single(Logs(application));
        Assert.Equal(100, entry.Id.Id);
        Assert.Equal("The request POST '/books/{id}/borrow' failed and was answered with the status 500.", entry.Message);
        Assert.Equal(reason, entry.Exception?.Message);
        Assert.Equal(hasInnerException, entry.Exception?.InnerException is not null);
    }

    // A function that returns a task without being asynchronous binds to the synchronous adding,
    // which would encode the task rather than wait for it, and send its internals to the caller, so
    // a task is refused as fields that cannot be used.
    [Theory]
    [InlineData("a task")]
    [InlineData("a task without a result")]
    [InlineData("a task that is still running")]
    [InlineData("a value task")]
    [InlineData("a value task without a result")]
    [InlineData("a configured task")]
    [InlineData("a configured task without a result")]
    [InlineData("a configured value task")]
    [InlineData("a configured value task without a result")]
    [InlineData("a yield")]
    [InlineData("a configured asynchronous sequence")]
    public async Task AnswersATaskAsTheFieldsWith500(string fields)
    {
        var running = new TaskCompletionSource<object?>();
        await using var application = await AddingAsync(_ => fields switch
        {
            "a task" => Task.FromResult(new { id = 1 }),
            "a task without a result" => Task.CompletedTask,
            "a task that is still running" => running.Task,
            "a value task" => new ValueTask<int>(1),
            "a value task without a result" => ValueTask.CompletedTask,
            "a configured task" => Task.FromResult(new { id = 1 }).ConfigureAwait(true),
            "a configured task without a result" => Task.CompletedTask.ConfigureAwait(true),
            "a configured value task" => new ValueTask<int>(1).ConfigureAwait(true),
            "a configured value task without a result" => ValueTask.CompletedTask.ConfigureAwait(true),
            "a yield" => Task.Yield(),
            _ => AsyncEnumerable.Empty<int>().ConfigureAwait(true),
        });

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(InternalText, await BodyOf(response));

        var entry = Assert.Single(Logs(application));
        Assert.Equal(100, entry.Id.Id);
        Assert.Equal(TaskText, entry.Exception?.Message);
        Assert.Null(entry.Exception?.InnerException);
    }

    // An asynchronous function that returns a task without awaiting it has the task as its fields,
    // so it is refused as well. Neither CS1998, which the SDK of .NET 10 has dropped, nor IDE0390,
    // which is off by default, warns about it.
    [Theory]
    [InlineData("a task")]
    [InlineData("a task without a result")]
    [InlineData("a task that is still running")]
    [InlineData("a value task")]
    [InlineData("a value task without a result")]
    public async Task AnswersATaskAsTheFieldsOfAnAsynchronousFunctionWith500(string fields)
    {
        var running = new TaskCompletionSource<object?>();
        await using var application = await StartAsync(endpoints =>
            endpoints.MapCommand(
                "POST",
                "/books/{id}/borrow",
                (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader),
                NothingToDoDecider,
                async (handled, cancellationToken) =>
                {
                    await Task.Delay(1, cancellationToken);

                    return fields switch
                    {
                        "a task" => Task.FromResult(new { reader = handled.Command.Reader }),
                        "a task without a result" => Task.CompletedTask,
                        "a task that is still running" => running.Task,
                        "a value task" => new ValueTask<int>(1),
                        _ => ValueTask.CompletedTask,
                    };
                }));

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(InternalText, await BodyOf(response));

        var entry = Assert.Single(Logs(application));
        Assert.Equal(100, entry.Id.Id);
        Assert.Equal(TaskText, entry.Exception?.Message);
        Assert.Null(entry.Exception?.InnerException);
    }

    // An IResult of ASP.NET Core, such as the one of Results.Created, would be encoded next to the
    // revision rather than executed, so that the caller would get 200 and the internals of the
    // result, so it is refused as fields that cannot be used, from a synchronous function as from
    // an asynchronous one.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnswersAnIResultAsTheFieldsWith500(bool isAsynchronous)
    {
        await using var application = isAsynchronous
            ? await StartAsync(endpoints =>
                endpoints.MapCommand(
                    "POST",
                    "/books/{id}/borrow",
                    (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader),
                    NothingToDoDecider,
                    async (handled, cancellationToken) =>
                    {
                        await Task.Delay(1, cancellationToken);

                        return TypedResults.Created("/books/42", new { reader = handled.Command.Reader });
                    }))
            : await AddingAsync(_ => Results.Created("/books/42", new { id = 42 }));

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(InternalText, await BodyOf(response));

        var entry = Assert.Single(Logs(application));
        Assert.Equal(100, entry.Id.Id);
        Assert.Equal(HttpResultText, entry.Exception?.Message);
        Assert.Null(entry.Exception?.InnerException);
    }

    // The command has succeeded, so the caller learns that it has, and gets the revision to read
    // its own write with, while the failure of the fields is logged.
    [Fact]
    public async Task AnswersWithTheRevisionAloneWhenAddingFailsWithAStatus()
    {
        var failure = new TransientException("The files are gone.");
        await using var application = await AddingAsync(_ => throw failure);

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"revision":""}""" + "\n", await BodyOf(response));

        var entry = Assert.Single(Logs(application));
        Assert.Equal(102, entry.Id.Id);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal("The request POST '/books/{id}/borrow' succeeded, but was answered with its revision alone, since the fields to add could not be determined.", entry.Message);
        Assert.Same(failure, entry.Exception);
    }

    // An exception without a status of its own is answered the same way, whether it is a failure
    // at runtime, such as a service that cannot be reached, or a mistake of the application, since
    // the command has succeeded either way, and a caller that took a failure for a reason to send
    // it again would store its events twice.
    [Theory]
    [InlineData("a failure at runtime", false)]
    [InlineData("a failure at runtime", true)]
    [InlineData("a mistake of the application", false)]
    [InlineData("a mistake of the application", true)]
    public async Task AnswersWithTheRevisionAloneWhenAddingFailsWithoutAStatus(string kind, bool isAsynchronous)
    {
        Exception failure = kind == "a failure at runtime"
            ? new HttpRequestException("Connection refused (catalog:8080)")
            : new InvalidOperationException("The cover is not loaded.");
        await using var application = isAsynchronous
            ? await StartAsync(endpoints =>
                endpoints.MapCommand(
                    "POST",
                    "/books/{id}/borrow",
                    (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader),
                    NothingToDoDecider,
                    async (handled, cancellationToken) =>
                    {
                        await Task.Delay(1, cancellationToken);

                        throw failure;
                    }))
            : await AddingAsync(_ => throw failure);

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"revision":""}""" + "\n", await BodyOf(response));

        var entry = Assert.Single(Logs(application));
        Assert.Equal(102, entry.Id.Id);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Same(failure, entry.Exception);
    }

    // The fields are encoded as the application encodes its JSON, with its options, and only put
    // next to the revision.
    [Theory]
    [InlineData("a dictionary with integer keys")]
    [InlineData("a dictionary with keys out of order")]
    [InlineData("a dictionary with keys that are escaped")]
    [InlineData("a JSON element")]
    [InlineData("a value that encodes itself")]
    [InlineData("empty values that are left out")]
    [InlineData("names of their own and members that are left out")]
    [InlineData("numbers as strings")]
    [InlineData("values nested in objects")]
    [InlineData("collections that are null")]
    public async Task EncodesTheFieldsAsTheApplicationEncodesItsJson(string fields)
    {
        object value = fields switch
        {
            "a dictionary with integer keys" => new Dictionary<int, string> { [10] = "ten", [2] = "two", [-1] = "minus one" },
            "a dictionary with keys out of order" => new Dictionary<string, int> { ["b"] = 1, ["a"] = 2, ["A"] = 3, ["\u00e4"] = 4, [""] = 5 },
            "a dictionary with keys that are escaped" => new Dictionary<string, string> { ["<&>"] = "<&>" },
            "a JSON element" => JsonDocument.Parse("""{ "a" : [ 1, 2 ] , "html" : "<&>" }""").RootElement,
            "a value that encodes itself" => new EncodesItself(),
            "empty values that are left out" => new WithEmptyValues(null, 0, "kept"),
            "names of their own and members that are left out" => new WithNamesOfTheirOwn("42", "secret"),
            "numbers as strings" => new WithNumbersAsStrings(9_007_199_254_740_993L),
            "values nested in objects" => new Dictionary<string, object?> { ["list"] = new object?[] { 1, "two", null, true, 2.5 }, ["nested"] = new Dictionary<string, object?> { ["empty"] = null } },
            _ => new WithCollections(null, null, [new Shelf(null)]),
        };
        await using var application = await AddingAsync(_ => value);
        var encoded = JsonSerializer.Serialize(value, value.GetType(), application.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions);

        using var response = await SendAsync(application, "POST", "/books/42/borrow", """{"reader":"jane"}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"revision":"",""" + encoded[1..] + "\n", await BodyOf(response));
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    // A function that adds fields asynchronously is required by its overload, while the one that
    // adds them synchronously may be left out, which null stands for.
    [Fact]
    public async Task RefusesNullForAFunctionThatAddsFieldsAsynchronously()
    {
        await using var application = await StartAsync(_ => { });
        Func<HttpContext, BorrowRequest, NoUser, BorrowBook> toCommand = (httpContext, request, _) => new BorrowBook(BookOf(httpContext), request.Reader);
        Func<HttpContext, BorrowRequest, NoUser, CancellationToken, Task<BorrowBook>> toCommandAsync = (httpContext, request, _, _) => Task.FromResult(new BorrowBook(BookOf(httpContext), request.Reader));
        Func<Handled<BorrowBook>, CancellationToken, Task<object?>> addingAsync = (_, _) => Task.FromResult<object?>(null);

        Assert.Throws<ArgumentNullException>(() => application.MapCommand("POST", "/books", toCommand, BorrowBookDecider, (Func<Handled<BorrowBook>, CancellationToken, Task<object?>>)null!));
        Assert.Throws<ArgumentNullException>(() => application.MapCommand("POST", "/books", toCommandAsync, BorrowBookDecider, (Func<Handled<BorrowBook>, CancellationToken, Task<object?>>)null!));
        Assert.Throws<ArgumentNullException>(() => application.MapCommand("POST", "/books", (Func<HttpContext, BorrowRequest, NoUser, BorrowBook>)null!, BorrowBookDecider, addingAsync));
        Assert.Throws<ArgumentNullException>(() => application.MapCommand("POST", "/books", (Func<HttpContext, BorrowRequest, NoUser, CancellationToken, Task<BorrowBook>>)null!, BorrowBookDecider, addingAsync));

        application.MapCommand("POST", "/books/sync", toCommand, BorrowBookDecider, (Func<Handled<BorrowBook>, object?>?)null);
        application.MapCommand("POST", "/books/async", toCommandAsync, BorrowBookDecider, (Func<Handled<BorrowBook>, object?>?)null);
    }

    private string BookOf(HttpContext httpContext) => $"{_books}/{httpContext.Request.RouteValues["id"]}";

    private Task<WebApplication> AddingAsync(Func<Handled<BorrowBook>, object?> adding) =>
        StartAsync(endpoints =>
            endpoints.MapCommand(
                "POST",
                "/books/{id}/borrow",
                (HttpContext httpContext, BorrowRequest request, NoUser _) => new BorrowBook(BookOf(httpContext), request.Reader),
                NothingToDoDecider,
                adding));

    private Task<WebApplication> StartAsync(Action<WebApplication> configure, Action<IServiceCollection>? configureServices = null) =>
        TestApplication.StartAsync(configure, services =>
        {
            services.AddPublicHttpApi();
            services.AddSingleton(new Store(database.Client, Source));
            configureServices?.Invoke(services);
        });

    private async Task<List<Event>> ReadAsync(string subject)
    {
        return await database.Client
            .ReadEventsAsync(subject, new ReadEventsOptions(Recursive: false), TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    [JsonConverter(typeof(EncodesToNullConverter))]
    public sealed class EncodesToNull;

    public sealed class EncodesToNullConverter : JsonConverter<EncodesToNull>
    {
        public override EncodesToNull Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, EncodesToNull value, JsonSerializerOptions options) => writer.WriteNullValue();
    }

    [JsonConverter(typeof(EncodesToNoJsonConverter))]
    public sealed class EncodesToNoJson;

    public sealed class EncodesToNoJsonConverter : JsonConverter<EncodesToNoJson>
    {
        public override EncodesToNoJson Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, EncodesToNoJson value, JsonSerializerOptions options)
        {
        }
    }

    [JsonConverter(typeof(FailsToEncodeConverter))]
    public sealed record FailsToEncode(Exception Failure);

    public sealed class FailsToEncodeConverter : JsonConverter<FailsToEncode>
    {
        public override FailsToEncode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, FailsToEncode value, JsonSerializerOptions options) => throw value.Failure;
    }

    [JsonConverter(typeof(EncodesItselfConverter))]
    public sealed class EncodesItself;

    public sealed class EncodesItselfConverter : JsonConverter<EncodesItself>
    {
        public override EncodesItself Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, EncodesItself value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString("html", "<b>&</b>");
            writer.WriteNumber("count", 3);
            writer.WriteEndObject();
        }
    }

    public sealed record WithEmptyValues(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Count,
        string Kept);

    public sealed record WithNamesOfTheirOwn(
        [property: JsonPropertyName("book_id")] string BookId,
        [property: JsonIgnore] string Secret)
    {
        internal string Internal => "not encoded";
    }

    public sealed record WithNumbersAsStrings(
        [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long Count);

    public sealed record WithCollections(List<string>? Tags, Dictionary<string, string>? Meta, List<Shelf> Shelves);

    public sealed record Shelf(List<string>? BookIds);
}
