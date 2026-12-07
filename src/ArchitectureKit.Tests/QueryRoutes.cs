using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using ArchitectureKit.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ArchitectureKit.Tests;

// What the tests of query routes share: an application whose user is named in X-User, a view of
// notes, and the queries and answers over it.
public static class QueryRoutes
{
    public const string UserHeader = "X-User";

    public const string InternalText = "An internal server error occurred.";

    public static readonly (string Name, string Value) AsGolo = (UserHeader, "golo");

    // Turns a request into a query for at most as many notes as ?limit says, or 10. A delegate
    // rather than a method, since C# infers the types of MapQuery from a delegate, but not from a
    // method group.
    public static readonly Func<HttpContext, NoBody, string, ListNotes> ToListNotes = (httpContext, _, user) =>
    {
        var limit = httpContext.Request.Query["limit"].ToString();
        if (limit.Length == 0)
        {
            return new ListNotes(10, user);
        }

        return int.TryParse(limit, CultureInfo.InvariantCulture, out var parsedLimit)
            ? new ListNotes(parsedLimit, user)
            : throw new MalformedRequestException("The limit must be a number.");
    };

    // A view of three notes, which has seen the events up to 3.
    public static InMemoryView<string, Note> NoteView()
    {
        var view = new InMemoryView<string, Note>(note => note.Id);
        Take(view, "1", "first");
        Take(view, "2", "second");
        Take(view, "3", "third");

        return view;
    }

    // Takes a note, as a projection of the event with the ID would.
    public static void Take(InMemoryView<string, Note> view, string eventId, string text)
    {
        view.Insert(Stored.Envelope($"/notes/{eventId}", eventId, new NoteTaken(text)), new Note(eventId, text));
        view.Seen(eventId);
    }

    public static Func<ListNotes, CancellationToken, Task<IReadOnlyList<string>>> Listing(InMemoryView<string, Note> view) =>
        async (query, cancellationToken) =>
        {
            var texts = new List<string>();
            await foreach (var note in view.AllAsync(cancellationToken))
            {
                if (texts.Count == query.Limit)
                {
                    break;
                }

                texts.Add(note.Text);
            }

            return texts;
        };

    public static Func<ListNotes, CancellationToken, Task<TResult>> Answering<TResult>(TResult result) =>
        (_, _) => Task.FromResult(result);

    // The reading of a kind of query route: none (Q), a revisioned one (R), or an awaiting one (A).
    public static Reading? ReadingOf(string kind, IRevisioned view) => kind switch
    {
        "R" => Reading.Revisioned(view),
        "A" => Reading.Awaiting(view),
        _ => null,
    };

    // Starts an application whose user is named in X-User, and which has no store, since queries
    // need none.
    public static Task<WebApplication> StartAsync(Action<WebApplication> configure, Action<IServiceCollection>? configureServices = null) =>
        TestApplication.StartAsync(configure, services =>
        {
            services.AddHttpApi<string>((httpContext, _) =>
            {
                var user = httpContext.Request.Headers[UserHeader].ToString();

                return user.Length == 0 ? throw new UnauthorizedException("No user is given.") : Task.FromResult(user);
            });
            configureServices?.Invoke(services);
        });

    public sealed record NoteTaken(string Text) : IEvent<NoteTaken>
    {
        public static string EventType => "io.architecturekit.test.query-route.note-taken";
    }

    public sealed record Note(string Id, string Text);

    public sealed record ListNotes(int Limit, string User);

    public sealed record LimitRequest(int Limit);

    // A view at a revision, which has reached every revision that it is asked for, unless it fails,
    // and logs what it is asked, and with which token.
    public sealed class SpyView(string? currentRevision, Exception? waitFailure = null, Exception? revisionFailure = null) : IRevisioned
    {
        public List<string> Log { get; } = [];

        public List<CancellationToken> Tokens { get; } = [];

        public Task<string?> GetRevisionAsync(CancellationToken cancellationToken = default)
        {
            Log.Add("revision");
            Tokens.Add(cancellationToken);

            return revisionFailure is null ? Task.FromResult(currentRevision) : Task.FromException<string?>(revisionFailure);
        }

        public Task WaitForAsync(string? revision, CancellationToken cancellationToken = default)
        {
            Log.Add($"wait for {revision}");
            Tokens.Add(cancellationToken);

            return waitFailure is null ? Task.CompletedTask : Task.FromException(waitFailure);
        }
    }
}
