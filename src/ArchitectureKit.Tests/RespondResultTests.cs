using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ArchitectureKit.Tests;

public class RespondResultTests
{
    [Fact]
    public async Task AnswersWithTheResult()
    {
        var exchange = new Exchange("QUERY", "/books");

        await HttpApi.RespondResultAsync(exchange.HttpContext, new BookItem("42", "Dune", ["Herbert"]));

        Assert.Equal(200, exchange.Status);
        Assert.Equal("application/json", exchange.ContentType);
        Assert.Equal("no-store", exchange.CacheControl);
        Assert.Equal("{\"id\":\"42\",\"title\":\"Dune\",\"authors\":[\"Herbert\"]}\n", exchange.Body);
        Assert.Empty(exchange.Logs);
    }

    // The result is encoded as every other answer of the application is, with the options that
    // ConfigureHttpJsonOptions sets.
    [Fact]
    public async Task EncodesTheResultWithTheOptionsOfTheApplication()
    {
        var exchange = new Exchange("QUERY", "/books", services =>
            services.ConfigureHttpJsonOptions(options => options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.KebabCaseLower));

        await HttpApi.RespondResultAsync(exchange.HttpContext, new { BookId = "42", PageCount = 412 });

        Assert.Equal("{\"book-id\":\"42\",\"page-count\":412}\n", exchange.Body);
    }

    // A list that is not there is not an empty one, which the answer keeps apart.
    [Fact]
    public async Task KeepsNullApartFromEmpty()
    {
        var exchange = new Exchange("QUERY", "/books");

        await HttpApi.RespondResultAsync(exchange.HttpContext, new { Missing = (List<string>?)null, Empty = new List<string>() });

        Assert.Equal("{\"missing\":null,\"empty\":[]}\n", exchange.Body);
    }

    [Fact]
    public async Task AnswersWithNull()
    {
        var exchange = new Exchange("QUERY", "/books");

        await HttpApi.RespondResultAsync<BookItem?>(exchange.HttpContext, null);

        Assert.Equal(200, exchange.Status);
        Assert.Equal("null\n", exchange.Body);
    }

    // As in ASP.NET Core, a result of a type derived from the declared one is encoded with all of
    // its fields, unless the declared type is polymorphic, which then decides.
    [Fact]
    public async Task EncodesTheResultByTheTypeItHas()
    {
        var exchange = new Exchange("QUERY", "/books");

        await HttpApi.RespondResultAsync<object>(exchange.HttpContext, new BookItem("42", "Dune", []));

        Assert.Equal("{\"id\":\"42\",\"title\":\"Dune\",\"authors\":[]}\n", exchange.Body);
    }

    // Behind a declared type of object, a resolver of the source generator encodes the result by
    // the type it has, which the resolver has to know.
    [Fact]
    public async Task EncodesAResultThatTheResolverOfTheApplicationKnows()
    {
        var exchange = new Exchange("QUERY", "/books", services =>
            services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolver = ResultJsonContext.Default));

        await HttpApi.RespondResultAsync<object>(exchange.HttpContext, new KnownBookItem("42", "Dune"));

        Assert.Equal(200, exchange.Status);
        Assert.Equal("{\"id\":\"42\",\"title\":\"Dune\"}\n", exchange.Body);
    }

    [Fact]
    public async Task AnswersWithAnInternalFailureForAResultThatTheResolverOfTheApplicationDoesNotKnow()
    {
        var exchange = new Exchange("QUERY", "/books", services =>
            services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolver = ResultJsonContext.Default));

        await HttpApi.RespondResultAsync(exchange.HttpContext, new BookItem("42", "Dune", []));

        Assert.Equal(500, exchange.Status);
        Assert.IsType<NotSupportedException>(Assert.Single(exchange.Logs).Exception?.InnerException);
    }

    // A task would be encoded rather than its result, which would send its internals to the caller,
    // so it is refused as a result that cannot be encoded. One that is still running is not waited
    // for, which would block the request.
    [Theory]
    [InlineData("a task")]
    [InlineData("a task without a result")]
    [InlineData("a task that is still running")]
    [InlineData("a value task")]
    [InlineData("a value task without a result")]
    [InlineData("a task behind object")]
    [InlineData("a configured task")]
    [InlineData("a configured task without a result")]
    [InlineData("a configured value task")]
    [InlineData("a configured value task without a result")]
    [InlineData("a yield")]
    [InlineData("a configured task behind object")]
    public async Task AnswersWithAnInternalFailureForATask(string result)
    {
        var exchange = new Exchange("QUERY", "/books");
        var running = new TaskCompletionSource<int>();

        await (result switch
        {
            "a task" => HttpApi.RespondResultAsync(exchange.HttpContext, Task.FromResult(1)),
            "a task without a result" => HttpApi.RespondResultAsync(exchange.HttpContext, Task.CompletedTask),
            "a task that is still running" => HttpApi.RespondResultAsync(exchange.HttpContext, running.Task),
            "a value task" => HttpApi.RespondResultAsync(exchange.HttpContext, new ValueTask<int>(1)),
            "a value task without a result" => HttpApi.RespondResultAsync(exchange.HttpContext, ValueTask.CompletedTask),
            "a task behind object" => HttpApi.RespondResultAsync<object>(exchange.HttpContext, Task.FromResult(1)),
            "a configured task" => HttpApi.RespondResultAsync(exchange.HttpContext, Task.FromResult(1).ConfigureAwait(true)),
            "a configured task without a result" => HttpApi.RespondResultAsync(exchange.HttpContext, Task.CompletedTask.ConfigureAwait(true)),
            "a configured value task" => HttpApi.RespondResultAsync(exchange.HttpContext, new ValueTask<int>(1).ConfigureAwait(true)),
            "a configured value task without a result" => HttpApi.RespondResultAsync(exchange.HttpContext, ValueTask.CompletedTask.ConfigureAwait(true)),
            "a yield" => HttpApi.RespondResultAsync(exchange.HttpContext, Task.Yield()),
            _ => HttpApi.RespondResultAsync<object>(exchange.HttpContext, Task.FromResult(1).ConfigureAwait(true)),
        });

        Assert.Equal(500, exchange.Status);
        Assert.Equal("An internal server error occurred.", exchange.Message);

        var log = Assert.Single(exchange.Logs);
        Assert.Equal(100, log.Id.Id);
        Assert.IsType<InvalidOperationException>(log.Exception);
        Assert.Equal("The result must not be a task, which would not be awaited; await it before answering with it.", log.Exception.Message);
        Assert.Null(log.Exception.InnerException);
    }

    // An asynchronous sequence cannot be encoded in full before anything is written, and one that
    // is configured would be encoded as an empty object, so it is refused as a result that cannot be
    // encoded, with a text that says to collect it first.
    [Theory]
    [InlineData("an asynchronous sequence")]
    [InlineData("a configured asynchronous sequence")]
    [InlineData("an asynchronous sequence behind object")]
    public async Task AnswersWithAnInternalFailureForAnAsynchronousSequence(string result)
    {
        var exchange = new Exchange("QUERY", "/books");

        await (result switch
        {
            "an asynchronous sequence" => HttpApi.RespondResultAsync(exchange.HttpContext, AsyncEnumerable.Empty<int>()),
            "a configured asynchronous sequence" => HttpApi.RespondResultAsync(exchange.HttpContext, AsyncEnumerable.Empty<int>().ConfigureAwait(true)),
            _ => HttpApi.RespondResultAsync<object>(exchange.HttpContext, AsyncEnumerable.Range(1, 3)),
        });

        Assert.Equal(500, exchange.Status);
        Assert.Equal("An internal server error occurred.", exchange.Message);

        var log = Assert.Single(exchange.Logs);
        Assert.Equal(100, log.Id.Id);
        Assert.IsType<InvalidOperationException>(log.Exception);
        Assert.Equal("The result must not be an asynchronous sequence, which cannot be encoded; collect it before answering with it, for example with ToListAsync.", log.Exception.Message);
        Assert.Null(log.Exception.InnerException);
    }

    // An IResult would be encoded as JSON rather than executed, which would answer with 200 and the
    // internals of the result, so it is refused as a result that cannot be encoded.
    [Theory]
    [InlineData("an IResult")]
    [InlineData("a typed result")]
    [InlineData("an IResult behind object")]
    public async Task AnswersWithAnInternalFailureForAnIResult(string result)
    {
        var exchange = new Exchange("QUERY", "/books");

        await (result switch
        {
            "an IResult" => HttpApi.RespondResultAsync(exchange.HttpContext, Results.NotFound()),
            "a typed result" => HttpApi.RespondResultAsync(exchange.HttpContext, TypedResults.Created("/books/42", new BookItem("42", "Dune", ["Herbert"]))),
            _ => HttpApi.RespondResultAsync<object>(exchange.HttpContext, Results.NotFound()),
        });

        Assert.Equal(500, exchange.Status);
        Assert.Equal("An internal server error occurred.", exchange.Message);

        var log = Assert.Single(exchange.Logs);
        Assert.Equal(100, log.Id.Id);
        Assert.IsType<InvalidOperationException>(log.Exception);
        Assert.Equal("The result must not be an IResult, which would be encoded rather than executed; for another status code, throw the exception that stands for it, such as a NotFoundException.", log.Exception.Message);
        Assert.Null(log.Exception.InnerException);
    }

    // The result is encoded before anything is written, so that a result that cannot be encoded,
    // which is a mistake of the application, is answered with 500 rather than half an answer.
    [Fact]
    public async Task AnswersWithAnInternalFailureForAResultThatCannotBeEncoded()
    {
        var exchange = new Exchange("QUERY", "/books");

        await HttpApi.RespondResultAsync(exchange.HttpContext, new { Rating = double.NaN });

        Assert.Equal(500, exchange.Status);
        Assert.Equal("no-store", exchange.CacheControl);
        Assert.Equal("An internal server error occurred.", exchange.Message);

        var log = Assert.Single(exchange.Logs);
        Assert.Equal(100, log.Id.Id);
        Assert.IsType<InvalidOperationException>(log.Exception);
        Assert.IsType<ArgumentException>(log.Exception.InnerException);
    }

    // An exception with a status of its own that the encoding throws, such as one of a converter of
    // the application, is a mistake of the application all the same, and not about the request.
    [Fact]
    public async Task AnswersWithAnInternalFailureWhateverTheEncodingThrows()
    {
        var exchange = new Exchange("QUERY", "/books", services =>
            services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new FailingConverter())));

        await HttpApi.RespondResultAsync(exchange.HttpContext, new BookItem("42", "Dune", []));

        Assert.Equal(500, exchange.Status);
        Assert.Equal("An internal server error occurred.", exchange.Message);
        Assert.IsType<NotFoundException>(Assert.Single(exchange.Logs).Exception?.InnerException);
    }

    public static TheoryData<string> ResultsThatHoldAValueWhoseEncodingThrows =>
    [
        "the value itself",
        "the value in a list",
        "the value in a field",
        "the value in a dictionary",
        "the value in a list of any type",
        "the value in a nested record",
    ];

    // The result is encoded as a whole, so a converter that throws anywhere in it is answered and
    // logged as the mistake of the application that it is, with the stack that shows where.
    [Theory]
    [MemberData(nameof(ResultsThatHoldAValueWhoseEncodingThrows))]
    public async Task AnswersAResultThatHoldsAValueWhoseEncodingThrowsWithAnInternalFailureAndLogsIt(string result)
    {
        var exchange = new Exchange("QUERY", "/notes");

        await HttpApi.RespondResultAsync(exchange.HttpContext, ResultThatHolds(result));

        Assert.Equal(500, exchange.Status);
        Assert.Equal("application/json", exchange.ContentType);
        Assert.Equal("no-store", exchange.CacheControl);
        Assert.Equal("An internal server error occurred.", exchange.Message);

        var log = Assert.Single(exchange.Logs);
        Assert.Equal(LogLevel.Error, log.Level);
        Assert.Equal(100, log.Id.Id);
        Assert.Equal("The request QUERY '/notes' failed and was answered with the status 500.", log.Message);
        Assert.Equal("The result could not be encoded.", log.Exception?.Message);

        var thrown = Assert.IsType<InvalidOperationException>(log.Exception?.InnerException);
        Assert.Equal("The encoder is broken.", thrown.Message);
        Assert.Contains("ExplosiveConverter.Write", thrown.StackTrace, StringComparison.Ordinal);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesNull()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.RespondResultAsync(null!, new BookItem("42", "Dune", [])));
    }

    private static object ResultThatHolds(string result) => result switch
    {
        "the value itself" => new Explosive(),
        "the value in a list" => new[] { new Explosive() },
        "the value in a field" => new ExplosiveNotes([new Explosive()]),
        "the value in a dictionary" => new Dictionary<string, Explosive> { ["note"] = new() },
        "the value in a list of any type" => new object[] { new Explosive() },
        "the value in a nested record" => new ExplosiveShelf(new ExplosiveRow(new Explosive())),
        _ => throw new ArgumentOutOfRangeException(nameof(result), result, "The result is unknown."),
    };

    private sealed record BookItem(string Id, string Title, IReadOnlyList<string> Authors);

    // A value whose encoding throws, wherever it is, as a converter of the application may.
    [JsonConverter(typeof(ExplosiveConverter))]
    private sealed record Explosive;

    private sealed record ExplosiveNotes(List<Explosive> Notes);

    private sealed record ExplosiveShelf(ExplosiveRow Row);

    private sealed record ExplosiveRow(Explosive Note);

    private sealed class ExplosiveConverter : JsonConverter<Explosive>
    {
        public override Explosive Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, Explosive value, JsonSerializerOptions options) =>
            throw new InvalidOperationException("The encoder is broken.");
    }

    private sealed class FailingConverter : JsonConverter<BookItem>
    {
        public override BookItem Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, BookItem value, JsonSerializerOptions options) =>
            throw new NotFoundException("The book was not found.");
    }
}

public sealed record KnownBookItem(string Id, string Title);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(KnownBookItem))]
internal sealed partial class ResultJsonContext : JsonSerializerContext;
