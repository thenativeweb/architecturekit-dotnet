using System;
using System.Text.Json;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class RespondTests
{
    // The revision of a write is the highest ID among its events, whatever their order.
    [Fact]
    public async Task AnswersWithTheRevisionOfAWrite()
    {
        var exchange = new Exchange();

        await HttpApi.RespondAsync(exchange.HttpContext, [EventWithId("1"), EventWithId("3"), EventWithId("2")]);

        Assert.Equal(200, exchange.Status);
        Assert.Equal("application/json", exchange.ContentType);
        Assert.Equal("no-store", exchange.CacheControl);
        Assert.False(exchange.HttpContext.Response.Headers.ContainsKey("Revision"));
        Assert.Equal("{\"revision\":\"3\"}\n", exchange.Body);
    }

    // A write without events has no revision, which the answer says with an empty one, as in every
    // other language of the kit.
    [Fact]
    public async Task AnswersWithAnEmptyRevisionForAWriteWithoutEvents()
    {
        var exchange = new Exchange();

        await HttpApi.RespondAsync(exchange.HttpContext, []);

        Assert.Equal(200, exchange.Status);
        Assert.Equal("{\"revision\":\"\"}\n", exchange.Body);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesNull()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.RespondAsync(null!, []));
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.RespondAsync(new Exchange().HttpContext, null!));
    }

    private static Event EventWithId(string eventId) =>
        EventSourcingDbModelFactory.Event(
            id: eventId,
            time: DateTimeOffset.UnixEpoch,
            source: "https://architecturekit.test",
            subject: "/books/42",
            type: "io.architecturekit.test.http.book-borrowed",
            data: JsonSerializer.SerializeToElement(new { }));
}
