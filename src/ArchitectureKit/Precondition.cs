using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using EventSourcingDb;
using DatabasePrecondition = EventSourcingDb.Types.Precondition;

namespace ArchitectureKit;

/// <summary>
/// A condition that must hold for the events of a command to be written. Every command declares
/// at least one, so that writing without any check is always a decision, never an oversight.
/// </summary>
/// <remarks>
/// <para>
/// Create one with <see cref="OnPristineSubject"/>, <see cref="OnPopulatedSubject"/>,
/// <see cref="OnEventId"/>, <see cref="OnStateRead"/>, or <see cref="Unconditionally"/>, or with
/// <see cref="Require"/> for any other precondition of the client, such as an EventQL query.
/// </para>
/// <para>
/// Two preconditions are equal if they are made the same way and the database checks the same for
/// them. Options of the client that leave a check to the subject alone are the same as no options,
/// which is what they mean to the database. <see cref="OnEventId"/> and <see cref="Require"/> with
/// the same revision check are not equal, since only the former has its ID checked before anything
/// is read.
/// </para>
/// </remarks>
public sealed record Precondition
{
    // What the database checks is compared as the JSON the client sends for it, since the payloads
    // of the preconditions of the client are internal to it. The options of a check of a subject
    // are left out if they change nothing, which is what no options mean to the database.
    private static readonly JsonSerializerOptions _checkedOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,

        // The JSON is shown in messages, rather than embedded in HTML, so it is written with the
        // relaxed encoder, which leaves letters and the characters of HTML as they are, to keep it
        // readable. It still escapes characters outside the Basic Multilingual Plane, such as
        // emoji, and invisible ones.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonNode _unchangedOptions = new JsonObject { ["recursive"] = false };

    private readonly Kind _kind;

    private readonly DatabasePrecondition? _required;

    private readonly string? _subject;

    private readonly string? _eventId;

    private Precondition(Kind kind, DatabasePrecondition? required = null, string? subject = null, string? eventId = null)
    {
        _kind = kind;
        _required = required;
        _subject = subject;
        _eventId = eventId;
    }

    private enum Kind
    {
        Required,
        OnEventId,
        OnStateRead,
        Unconditionally,
    }

    /// <summary>
    /// Gets the precondition of the client that the database checks for this one: the one
    /// <see cref="Require"/> made it from, which is how <see cref="OnPristineSubject"/> and
    /// <see cref="OnPopulatedSubject"/> make theirs, or the revision check of the client for
    /// <see cref="OnEventId"/>. For any other, it is null.
    /// </summary>
    public DatabasePrecondition? Database => _kind switch
    {
        Kind.Required => _required,
        Kind.OnEventId => DatabasePrecondition.IsSubjectOnEventIdPrecondition(Subject, EventId),
        _ => null,
    };

    /// <summary>
    /// Gets whether this precondition was made with <see cref="OnStateRead"/>.
    /// </summary>
    public bool IsOnStateRead => _kind == Kind.OnStateRead;

    /// <summary>
    /// Gets whether this precondition was made with <see cref="Unconditionally"/>.
    /// </summary>
    public bool IsUnconditional => _kind == Kind.Unconditionally;

    // The subject and the ID that OnEventId was given. The ID is checked before anything is read,
    // since it usually comes from the caller.
    internal string Subject => _subject ?? throw new InvalidOperationException("Only a precondition made with OnEventId has a subject of its own.");

    internal string EventId => _eventId ?? throw new InvalidOperationException("Only a precondition made with OnEventId has an event ID.");

    /// <summary>
    /// Makes a precondition of the client one of a command, for one that the kit has no method of
    /// its own for, such as an EventQL query:
    /// <c>Precondition.Require(EventSourcingDb.Types.Precondition.IsEventQlQueryTruePrecondition(query))</c>.
    /// </summary>
    /// <remarks>
    /// For a subject that has to be pristine or populated, or on a certain event, use
    /// <see cref="OnPristineSubject"/>, <see cref="OnPopulatedSubject"/>, or
    /// <see cref="OnEventId"/>.
    /// </remarks>
    /// <param name="precondition">The precondition of the client.</param>
    /// <returns>The precondition.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="precondition"/> is null.</exception>
    public static Precondition Require(DatabasePrecondition precondition)
    {
        ArgumentNullException.ThrowIfNull(precondition);

        return new Precondition(Kind.Required, required: precondition);
    }

    /// <summary>
    /// Lets the events be written only if the subject has no events yet, which is what a command
    /// that creates something usually declares. It is the same as <see cref="Require"/> with the
    /// precondition <c>IsSubjectPristinePrecondition</c> of the client.
    /// </summary>
    /// <param name="subject">The subject that has to be pristine.</param>
    /// <returns>The precondition.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subject"/> is null.</exception>
    public static Precondition OnPristineSubject(string subject)
    {
        ArgumentNullException.ThrowIfNull(subject);

        return Require(DatabasePrecondition.IsSubjectPristinePrecondition(subject));
    }

    /// <summary>
    /// Lets the events be written only if the subject has events already, for a command that acts
    /// on something that has to exist. It is the same as <see cref="Require"/> with the
    /// precondition <c>IsSubjectPopulatedPrecondition</c> of the client.
    /// </summary>
    /// <remarks>
    /// It needs EventSourcingDB 1.2 or later, which added this precondition. An older database
    /// refuses the write, which then fails with a <see cref="PermanentException"/>.
    /// </remarks>
    /// <param name="subject">The subject that has to be populated.</param>
    /// <returns>The precondition.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subject"/> is null.</exception>
    public static Precondition OnPopulatedSubject(string subject)
    {
        ArgumentNullException.ThrowIfNull(subject);

        return Require(DatabasePrecondition.IsSubjectPopulatedPrecondition(subject));
    }

    /// <summary>
    /// Lets the events be written only if the last event of the subject is the one with the given
    /// ID, for a command that was decided on a revision the caller hands over. For the revision of
    /// the state that the store reads, use <see cref="OnStateRead"/> instead.
    /// </summary>
    /// <remarks>
    /// The ID usually comes from the caller, so it is checked with <see cref="Revision.Parse"/>
    /// before anything is read, and one that is not a revision, such as an empty one, fails with
    /// a <see cref="NotARevisionException"/> that names it, rather than with a malformed request
    /// that the database refuses. Otherwise, it is the same as <see cref="Require"/> with the
    /// precondition <c>IsSubjectOnEventIdPrecondition</c> of the client, which leaves the ID to
    /// the database.
    /// </remarks>
    /// <param name="subject">The subject whose last event it has to be.</param>
    /// <param name="eventId">The ID of the event.</param>
    /// <returns>The precondition.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subject"/> or <paramref name="eventId"/> is null.</exception>
    public static Precondition OnEventId(string subject, string eventId)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(eventId);

        return new Precondition(Kind.OnEventId, subject: subject, eventId: eventId);
    }

    /// <summary>
    /// Lets the events be written only if nothing has been written to the subject since the store
    /// read the state the command was decided on. For a subject without events, it requires the
    /// subject to still be pristine.
    /// </summary>
    /// <remarks>
    /// Use it when the command decides on the state that the store reads, rather than on a
    /// revision the caller hands over, which only the store knows.
    /// </remarks>
    /// <returns>The precondition.</returns>
    public static Precondition OnStateRead() => new(Kind.OnStateRead);

    /// <summary>
    /// Writes the events whatever has been written to the subject in the meantime. It cannot be
    /// combined with other preconditions.
    /// </summary>
    /// <returns>The precondition.</returns>
    public static Precondition Unconditionally() => new(Kind.Unconditionally);

    /// <summary>
    /// Checks that a command declares its preconditions in a way the store can honor, as the store
    /// does before it reads anything.
    /// </summary>
    /// <remarks>
    /// A command that declares no preconditions, <see cref="Unconditionally"/> together with
    /// others, or a precondition that is null, is a mistake in the code. Only if there is none, the
    /// first ID of <see cref="OnEventId"/> that is not a revision is refused, so that a mistake in
    /// the code is not hidden behind one of the caller.
    /// </remarks>
    /// <param name="command">The command to check.</param>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is null.</exception>
    /// <exception cref="PermanentException">The command declares its preconditions in a way the store cannot honor.</exception>
    /// <exception cref="NotARevisionException">An ID of <see cref="OnEventId"/> is not a revision.</exception>
    public static void Check(ICommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        _ = CheckedOf(command);
    }

    // Checks the preconditions of a command as Check does, and returns them, so that the store works
    // on the very preconditions it checked, even for a command that returns new ones every time.
    internal static IReadOnlyList<Precondition> CheckedOf(ICommand command)
    {
        // A command may return null although its type says otherwise, which declares none, too.
        var declared = (command.Preconditions ?? []).ToArray();
        var commandName = TypeNames.Of(command.GetType());

        if (declared.Length == 0)
        {
            throw new PermanentException(
                $"The command '{commandName}' declares no preconditions; use Precondition.Unconditionally() to write without any.");
        }

        if (declared.Any(precondition => precondition is null))
        {
            throw new PermanentException($"The command '{commandName}' declares a precondition that is null.");
        }

        if (declared.Length > 1 && declared.Any(precondition => precondition.IsUnconditional))
        {
            throw new PermanentException($"The command '{commandName}' combines Precondition.Unconditionally() with other preconditions.");
        }

        foreach (var precondition in declared.Where(precondition => precondition._kind == Kind.OnEventId))
        {
            Revision.Parse(precondition.EventId);
        }

        return declared;
    }

    // Checks the preconditions of a write the way CheckedOf checks those of a command, except that
    // OnStateRead has nothing to refer to, and turns them into the ones the database checks, in
    // their order, so that the index by which the database names a precondition that did not hold
    // is the index of the given one. Like CheckedOf, it checks the IDs of OnEventId last.
    internal static IReadOnlyList<DatabasePrecondition> ResolveForWrite(IEnumerable<Precondition> preconditions)
    {
        var declared = preconditions.ToArray();

        if (declared.Length == 0)
        {
            throw new PermanentException("A write declares no preconditions; use Precondition.Unconditionally() to write without any.");
        }

        var resolved = new List<DatabasePrecondition>(declared.Length);
        foreach (var precondition in declared)
        {
            if (precondition is null)
            {
                throw new PermanentException("A write declares a precondition that is null.");
            }

            if (precondition._kind == Kind.OnStateRead)
            {
                throw new PermanentException(
                    "A write reads no state, so Precondition.OnStateRead() has nothing to guard; use OnPristineSubject, OnPopulatedSubject, OnEventId, or Require instead.");
            }

            if (precondition._kind == Kind.Unconditionally && declared.Length > 1)
            {
                throw new PermanentException("A write combines Precondition.Unconditionally() with other preconditions.");
            }

            if (precondition.Database is { } database)
            {
                resolved.Add(database);
            }
        }

        foreach (var precondition in declared.Where(precondition => precondition._kind == Kind.OnEventId))
        {
            Revision.Parse(precondition.EventId);
        }

        return resolved;
    }

    // Turns the declared preconditions into the ones the database checks, given the ID of the last
    // event the state was read up to, which is null for a subject without events. Every declared
    // precondition turns into exactly one, in the order they are declared, and none is added, so
    // that the index by which the database names a precondition that did not hold is the index of
    // the declared one. Only Unconditionally turns into none, but a command declares it alone, so
    // then nothing is checked at all.
    internal static IReadOnlyList<DatabasePrecondition> Resolve(string subject, IReadOnlyList<Precondition> declared, string? lastEventId)
    {
        var resolved = new List<DatabasePrecondition>(declared.Count);

        foreach (var precondition in declared)
        {
            if (precondition._kind == Kind.OnStateRead)
            {
                resolved.Add(lastEventId is null
                    ? DatabasePrecondition.IsSubjectPristinePrecondition(subject)
                    : DatabasePrecondition.IsSubjectOnEventIdPrecondition(subject, lastEventId));
            }
            else if (precondition.Database is { } database)
            {
                resolved.Add(database);
            }
        }

        return resolved;
    }

    // Returns the declared precondition that the database names as the one that did not hold, or
    // null if it names none. A database that offers the v2 API refuses such a write with the code
    // precondition-violated, and names the index of the precondition among those of the write in
    // the details, as in {"precondition":1}, which is its index among the declared ones, since
    // Resolve keeps their order. A database that offers just the v1 API names none. Details that
    // cannot be read, that hold no index, or one beyond the declared preconditions, name none
    // either, rather than one the kit would have to guess.
    internal static Precondition? Violated(Exception failure, IReadOnlyList<Precondition> declared)
    {
        if (DatabaseFailures.Find<DbApiException>(failure) is not { Code: ErrorCodes.PreconditionViolated, Details: { ValueKind: JsonValueKind.Object } details })
        {
            return null;
        }

        if (!details.TryGetProperty("precondition", out var index) || index.ValueKind != JsonValueKind.Number || !index.TryGetInt32(out var position))
        {
            return null;
        }

        return position >= 0 && position < declared.Count ? declared[position] : null;
    }

    /// <inheritdoc/>
    public bool Equals(Precondition? other) =>
        other is not null && _kind == other._kind && string.Equals(Checked(), other.Checked(), StringComparison.Ordinal);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(_kind, Checked());

    /// <summary>
    /// Returns the precondition as the method that made it, with the JSON of the precondition of
    /// the client that the database checks for it, such as
    /// <c>Precondition.Require({"type":"isSubjectPristine","payload":{"subject":"/books/42"}})</c>.
    /// </summary>
    /// <returns>The precondition as text.</returns>
    public override string ToString()
    {
        var madeBy = _kind == Kind.Required ? nameof(Require) : _kind.ToString();

        return $"Precondition.{madeBy}({Checked()})";
    }

    // Returns what the database checks for this precondition, as the JSON the client sends for it,
    // without options that change nothing, or the empty string if the database checks nothing of
    // its own for it.
    private string Checked()
    {
        if (Database is not { } database)
        {
            return string.Empty;
        }

        var checkedNode = JsonSerializer.SerializeToNode(database, _checkedOptions);
        if (checkedNode?["payload"] is JsonObject payload && JsonNode.DeepEquals(payload["options"], _unchangedOptions))
        {
            payload.Remove("options");
        }

        return checkedNode?.ToJsonString(_checkedOptions) ?? string.Empty;
    }
}
