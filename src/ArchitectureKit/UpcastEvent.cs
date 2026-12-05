using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using EventSourcingDb.Types;

namespace ArchitectureKit;

/// <summary>
/// A stored event as upcasters see it: its type and its data, which an upcaster changes, and its
/// subject, ID, time, and source, which it reads.
/// </summary>
/// <remarks>
/// <para>
/// It is not an event of the client, since an upcasted event is never stored: it has no hash and
/// no signature of its own, and it is never written back.
/// </para>
/// <para>
/// An upcaster derives the events it returns from the one it gets, with a <c>with</c> expression,
/// since an event created with the constructor would carry the subject <c>/</c> and the ID
/// <c>0</c> into the state or the projection. The data is a tree that can be changed, which a
/// <c>with</c> expression shares rather than copies, so every event an upcaster returns needs data
/// of its own, such as a copy made with <see cref="JsonNode.DeepClone"/>.
/// </para>
/// <para>
/// Two events are equal if they have the same values, and their data holds the same JSON.
/// </para>
/// </remarks>
public sealed record UpcastEvent
{
    private readonly string _type;

    private readonly JsonNode _data;

    /// <summary>
    /// Initializes a stored event of the given type with the given data, with the ID <c>0</c>, on
    /// the subject <c>/</c>, without a source, at the start of 1970. It is meant for a test of a
    /// single upcaster, which the test calls directly.
    /// </summary>
    /// <param name="type">The event type.</param>
    /// <param name="data">The data of the event.</param>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> or <paramref name="data"/> is null.</exception>
    public UpcastEvent(string type, JsonNode data)
        : this(type, data, subject: "/", id: "0", DateTimeOffset.UnixEpoch, source: string.Empty)
    {
    }

    private UpcastEvent(string type, JsonNode data, string subject, string id, DateTimeOffset time, string source)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(data);

        _type = type;
        _data = data;
        Subject = subject;
        Id = id;
        Time = time;
        Source = source;
    }

    /// <summary>
    /// Gets the event type, which an upcaster sets to the one of the next version.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public string Type
    {
        get => _type;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _type = value;
        }
    }

    /// <summary>
    /// Gets the data of the event, which an upcaster sets to the shape of the next version.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public JsonNode Data
    {
        get => _data;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _data = value;
        }
    }

    /// <summary>
    /// Gets the subject the event was stored on.
    /// </summary>
    public string Subject { get; }

    /// <summary>
    /// Gets the ID of the event.
    /// </summary>
    public string Id { get; }

    /// <summary>
    /// Gets the time the event was stored at.
    /// </summary>
    public DateTimeOffset Time { get; }

    /// <summary>
    /// Gets the source of the event.
    /// </summary>
    public string Source { get; }

    /// <inheritdoc/>
    public bool Equals(UpcastEvent? other) =>
        other is not null
        && string.Equals(Type, other.Type, StringComparison.Ordinal)
        && JsonNode.DeepEquals(Data, other.Data)
        && string.Equals(Subject, other.Subject, StringComparison.Ordinal)
        && string.Equals(Id, other.Id, StringComparison.Ordinal)
        && Time == other.Time
        && string.Equals(Source, other.Source, StringComparison.Ordinal);

    // The data is left out, since it can be changed, which would change the hash code of an event
    // that is a key of a dictionary. Equal events have equal hash codes all the same.
    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Type, Subject, Id, Time, Source);

    // Takes a stored event, for the upcasters to see. Its data is read into a tree of its own, so
    // that an upcaster that changes it changes nothing else.
    internal static UpcastEvent FromStored(Event @event)
    {
        // The database refuses an event without data, so this holds for every event it stores.
        var data = JsonSerializer.SerializeToNode(@event.Data)
            ?? throw new PermanentException($"The event {Quoted.Of(@event.Id)} on the subject {Quoted.Of(@event.Subject)} has no data.");

        return new UpcastEvent(@event.Type, data, @event.Subject, @event.Id, @event.Time, @event.Source);
    }
}
