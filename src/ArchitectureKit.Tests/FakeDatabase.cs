using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;

namespace ArchitectureKit.Tests;

// A request as it arrived at a FakeDatabase.
public sealed record FakeRequest(string Method, string Path, string? Body);

// Stands in for EventSourcingDB within the process, as the handler of the HttpClient of a real
// client, for the answers a running database does not give on demand, such as a status of a proxy
// in front of it or an error within a stream. It answers the question which API it offers as a
// database with the given API does, records every other request, and answers it with what respond
// returns.
public sealed class FakeDatabase(string apiVersion, Func<FakeRequest, HttpResponseMessage> respond) : HttpMessageHandler
{
    public const string ReadEventsPath = "/api/v2/data/read-events";

    public const string WriteEventsPath = "/api/v2/data/write-events";

    public const string ObserveEventsPath = "/api/v2/data/observe-events";

    public const string ReadEventTypesPath = "/api/v2/data/read-event-types";

    public const string RegisterEventSchemaPath = "/api/v2/data/register-event-schema";

    private const string ProbePath = "/api/v2/system/ping";

    // The last line of a stream of the v2 API, without which the stream counts as cut off.
    private const string End = """{"type":"end","data":{}}""";

    // The hash of the event that every chain starts from, which the database gives the first event
    // it stores.
    private const string FirstPredecessorHash = "0000000000000000000000000000000000000000000000000000000000000000";

    private readonly ConcurrentQueue<FakeRequest> _requests = new();

    public FakeDatabase(Func<FakeRequest, HttpResponseMessage> respond)
        : this("v2", respond)
    {
    }

    public IReadOnlyList<FakeRequest> Requests => [.. _requests];

    // Tells the paths the database cannot be reached on, as if it vanished: a request to one fails
    // before anything of its body is sent, so that the client knows that nothing was stored.
    public Func<string, bool> IsUnreachable { get; init; } = _ => false;

    public IClient CreateClient(ClientOptions? options = null)
    {
        return new Client(new HttpClient(this) { BaseAddress = new Uri("http://eventsourcingdb.test") }, options ?? new ClientOptions(), dataSerializerOptions: null, logger: null);
    }

    // Answers a read with the given events, which come from HashedEvents, as the given API streams
    // them.
    public static HttpResponseMessage Events(string apiVersion, IEnumerable<string> events)
    {
        var lines = events.Select(@event => Item(apiVersion, "event", @event));

        return Stream(apiVersion == "v2" ? [.. lines, End] : [.. lines]);
    }

    public static HttpResponseMessage Events(IEnumerable<string> events) => Events("v2", events);

    // Answers an observation with the given events, after which the stream breaks off, as when a
    // proxy ends it or the database restarts, since the database never ends an observation.
    public static HttpResponseMessage CutOff(IEnumerable<string> events) =>
        Stream([.. events.Select(@event => Item("v2", "event", @event))]);

    // Answers an observation with the given events, after which the stream stays open until the
    // client stops reading, as a database does while no event is written.
    public static HttpResponseMessage Held(IEnumerable<string> events)
    {
        var text = string.Concat(events.Select(@event => Item("v2", "event", @event) + "\n"));
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new HeldStream(Encoding.UTF8.GetBytes(text))),
        };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-ndjson");
        response.Headers.TryAddWithoutValidation("Server", "EventSourcingDB/0.0.0");

        return response;
    }

    // Answers with an error of the v2 API, which the database reports with the status 200 within
    // the stream.
    // Answers a read of the event types with the given ones, each with its schema as JSON, or null
    // for one without a schema.
    public static HttpResponseMessage EventTypes(params (string Type, string? Schema)[] eventTypes)
    {
        var lines = eventTypes.Select(eventType => Item("v2", "eventType", $$"""{"type":"{{eventType.Type}}","hasEvents":true,"schema":{{eventType.Schema ?? "null"}}}"""));

        return Stream([.. lines, End]);
    }

    // Answers a request that the database accepted, such as the registration of a schema, with a
    // stream that holds nothing but its end.
    public static HttpResponseMessage Accepted() => Stream(End);

    public static HttpResponseMessage Error(string code, string description, string details = "{}")
    {
        return Stream(Item("v2", "error", $$"""{"code":"{{code}}","description":"{{description}}","details":{{details}}}"""), End);
    }

    public static HttpResponseMessage Stream(params string[] lines)
    {
        return Respond(HttpStatusCode.OK, string.Concat(lines.Select(line => line + "\n")), "application/x-ndjson");
    }

    // A line of a stream, which the v1 API calls an item with a payload, and the v2 API one with
    // data.
    public static string Item(string apiVersion, string type, string data)
    {
        return apiVersion == "v1"
            ? $$"""{"type":"{{type}}","payload":{{data}}}"""
            : $$"""{"type":"{{type}}","data":{{data}}}""";
    }

    // Answers with a status other than 200, with the text the database sends with it.
    public static HttpResponseMessage Status(HttpStatusCode status, string text, bool isFromEventSourcingDb = true)
    {
        return Respond(status, text + "\n", "text/plain", isFromEventSourcingDb);
    }

    // Answers with a status other than 200, whose text breaks off after its beginning, as when the
    // connection breaks while the text is read.
    public static HttpResponseMessage StatusWhoseTextBreaksOff(HttpStatusCode status, string beginning)
    {
        var content = new StreamContent(new TextThatBreaksOff(Encoding.UTF8.GetBytes(beginning)));
        content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");

        return Respond(status, content);
    }

    // Builds stored events of the subject, with the IDs 0, 1, and so on, and with their hashes
    // chained as the database chains them, with the first version of the hash.
    public static IReadOnlyList<string> HashedEvents(string subject, params (string Type, string Data)[] events)
    {
        var hashed = new List<string>();
        var predecessorHash = FirstPredecessorHash;

        for (var index = 0; index < events.Length; index++)
        {
            var (type, data) = events[index];
            var id = index.ToString(CultureInfo.InvariantCulture);
            const string time = "2026-12-05T12:00:00.000000000Z";
            const string source = "https://www.eventsourcingdb.io";
            const string dataContentType = "application/json";

            var metadata = string.Join("|", "1.0", id, predecessorHash, time, source, subject, type, dataContentType);
            var hash = Sha256(Sha256(metadata) + Sha256(data));

            hashed.Add($$"""{"specversion":"1.0","id":"{{id}}","time":"{{time}}","source":"{{source}}","subject":"{{subject}}","type":"{{type}}","datacontenttype":"{{dataContentType}}","data":{{data}},"hash":"{{hash}}","predecessorhash":"{{predecessorHash}}"}""");
            predecessorHash = hash;
        }

        return hashed;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath ?? "";
        if (request.Method == HttpMethod.Get && path == ProbePath)
        {
            return AnswerProbe();
        }

        if (IsUnreachable(path))
        {
            throw new HttpRequestException("Connection refused (eventsourcingdb.test:80).", new SocketException((int)SocketError.ConnectionRefused));
        }

        // The body is read as a connection reads it, without loading it into a buffer, which would
        // keep the client from telling how often a write was sent, and so whether a refusal tells
        // that nothing was stored.
        string? body = null;
        if (request.Content is not null)
        {
            using var buffer = new MemoryStream();
            await request.Content.CopyToAsync(buffer, cancellationToken);
            body = Encoding.UTF8.GetString(buffer.ToArray());
        }

        var fakeRequest = new FakeRequest(request.Method.Method, path, body);
        _requests.Enqueue(fakeRequest);

        return respond(fakeRequest);
    }

    private HttpResponseMessage AnswerProbe()
    {
        return apiVersion switch
        {
            "v1" => Respond(HttpStatusCode.NotFound, "404 page not found\n", "text/plain"),
            _ => Respond(
                HttpStatusCode.OK,
                """{"type":"event","data":{"specversion":"1.0","id":"0","source":"https://www.eventsourcingdb.io","type":"io.eventsourcingdb.api.ping-received","subject":"/api/v2/system/ping","time":"2026-12-05T12:00:00Z","datacontenttype":"application/json","data":{"message":"My God, it's full of stars."}}}""",
                "application/json"),
        };
    }

    private static HttpResponseMessage Respond(HttpStatusCode status, string body, string contentType, bool isFromEventSourcingDb = true)
    {
        return Respond(status, new StringContent(body, Encoding.UTF8, contentType), isFromEventSourcingDb);
    }

    private static HttpResponseMessage Respond(HttpStatusCode status, HttpContent content, bool isFromEventSourcingDb = true)
    {
        var response = new HttpResponseMessage(status)
        {
            Content = content,
        };
        if (isFromEventSourcingDb)
        {
            response.Headers.TryAddWithoutValidation("Server", "EventSourcingDB/0.0.0");
        }

        return response;
    }

    // Hands out the beginning of a text, and then fails as a connection that breaks off does,
    // rather than ending.
    private sealed class TextThatBreaksOff(byte[] beginning) : MemoryStream(beginning)
    {
        public override int Read(byte[] buffer, int offset, int count) => OrBreakOff(base.Read(buffer, offset, count));

        public override int Read(Span<byte> buffer) => OrBreakOff(base.Read(buffer));

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            OrBreakOff(await base.ReadAsync(buffer, offset, count, cancellationToken));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            OrBreakOff(await base.ReadAsync(buffer, cancellationToken));

        private static int OrBreakOff(int read) => read > 0 ? read : throw new IOException("The connection broke off.");
    }

    private static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

// Stands in for a database that cannot be reached at all: every request fails before anything of it
// is sent, as when the connection is refused.
public sealed class UnreachableDatabase : HttpMessageHandler
{
    public IClient CreateClient()
    {
        return new Client(new HttpClient(this) { BaseAddress = new Uri("http://eventsourcingdb.test") });
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        throw new HttpRequestException("Connection refused (eventsourcingdb.test:80).", new SocketException((int)SocketError.ConnectionRefused));
    }
}

// Stands in for a database that never answers, so that only a cancellation ends a request.
public sealed class SilentDatabase : HttpMessageHandler
{
    public IClient CreateClient()
    {
        return new Client(new HttpClient(this) { BaseAddress = new Uri("http://eventsourcingdb.test") });
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);

        throw new InvalidOperationException("A delay without end has ended.");
    }
}

// Hands out the given bytes, and then waits until the reader stops reading, as the body of an
// observation does while no event is written.
public sealed class HeldStream(byte[] bytes) : Stream
{
    private int _position;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_position < bytes.Length)
        {
            var count = Math.Min(buffer.Length, bytes.Length - _position);
            bytes.AsMemory(_position, count).CopyTo(buffer);
            _position += count;

            return count;
        }

        await Task.Delay(Timeout.Infinite, cancellationToken);

        throw new InvalidOperationException("A delay without end has ended.");
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
