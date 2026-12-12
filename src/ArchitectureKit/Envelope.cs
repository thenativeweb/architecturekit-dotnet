using System;
using System.Text.Json;
using EventSourcingDb.Types;

namespace ArchitectureKit;

/// <summary>
/// Creates envelopes, which hand out an event together with the metadata it was stored with.
/// </summary>
public static class Envelope
{
    /// <summary>
    /// Decodes a stored event into an event of the given type, in an envelope with its metadata,
    /// such as for the events that <see cref="Store.ExecuteAsync"/> returns or that
    /// <see cref="Store.ReadAsync"/> hands out.
    /// </summary>
    /// <remarks>
    /// The event is decoded as it is stored, without an upcaster.
    /// </remarks>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <param name="event">The stored event.</param>
    /// <returns>The envelope.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="event"/> is null.</exception>
    /// <exception cref="PermanentException">The event has another type, its data cannot be read, or its ID is not a revision.</exception>
    public static Envelope<TEvent> Decode<TEvent>(Event @event) where TEvent : IEvent<TEvent>
    {
        ArgumentNullException.ThrowIfNull(@event);

        // Decoding into the wrong type would otherwise leave the properties of the event empty
        // without a word.
        if (@event.Type != TEvent.EventType)
        {
            throw new PermanentException($"The event {Quoted.Of(@event.Id)} has the type {Quoted.Of(@event.Type)}, not {Quoted.Of(TEvent.EventType)}.");
        }

        return Wrap(@event, Read(@event.Id, @event.Type, () => @event.Data.Deserialize<TEvent>(JsonFormat.Options)));
    }

    /// <summary>
    /// Wraps a stored event as it is in an envelope, such as for a projection that takes the events
    /// as they are stored and hands them to a view.
    /// </summary>
    /// <param name="event">The stored event.</param>
    /// <returns>The envelope, whose data is the stored event.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="event"/> is null.</exception>
    /// <exception cref="PermanentException">The ID of the event is not a revision.</exception>
    public static Envelope<Event> Of(Event @event)
    {
        ArgumentNullException.ThrowIfNull(@event);

        return Wrap(@event, @event);
    }

    // Decodes an event that the upcasters of a typed projection returned for a stored event, as
    // Decode decodes a stored one, with the metadata of the stored event, and the type and the part
    // of the upcasted one. Its type is the one of the handler, so it needs no check.
    internal static Envelope<TEvent> DecodeUpcasted<TEvent>(Event stored, UpcastEvent upcasted, int part)
    {
        var data = Read(stored.Id, upcasted.Type, () => upcasted.Data.Deserialize<TEvent>(JsonFormat.Options));

        return Wrap(stored, data) with { Type = upcasted.Type, Part = part };
    }

    // The ID of an envelope is the revision of the event, which a view compares, so an event whose
    // ID is no revision is refused rather than handed on. The database never hands out one.
    private static Envelope<TData> Wrap<TData>(Event @event, TData data)
    {
        try
        {
            _ = Revision.Parse(@event.Id);
        }
        catch (NotARevisionException exception)
        {
            throw new PermanentException($"The event {Quoted.Of(@event.Id)} on the subject {Quoted.Of(@event.Subject)} has an ID that is not a revision.", exception);
        }

        return new Envelope<TData>
        {
            Id = @event.Id,
            Time = @event.Time,
            Source = @event.Source,
            Subject = @event.Subject,
            Type = @event.Type,
            TraceParent = @event.TraceParent,
            TraceState = @event.TraceState,
            Data = data,
        };
    }

    // Any exception of the serializer, or of a converter or a constructor it calls, means that the
    // data does not fit the type, so all of them are reported alike, as the states do.
    private static TEvent Read<TEvent>(string eventId, string eventType, Func<TEvent?> deserialize)
    {
        try
        {
            return deserialize() ?? throw new JsonException("The data is null.");
        }
        catch (Exception exception)
        {
            throw new PermanentException($"The data of the event {Quoted.Of(eventId)} of the type {Quoted.Of(eventType)} cannot be read.", exception) { HasForeignCause = true };
        }
    }
}

/// <summary>
/// An event together with the metadata it was stored with. Create one with
/// <see cref="Envelope.Decode{TEvent}(Event)"/> or <see cref="Envelope.Of(Event)"/>.
/// </summary>
/// <remarks>
/// An envelope is a public record, so that a test can build one and compare it.
/// </remarks>
/// <typeparam name="TEvent">The type of the event.</typeparam>
public sealed record Envelope<TEvent>
{
    /// <summary>
    /// Gets the ID of the event, which is its revision.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Gets the part of the event, which tells the events apart that an upcaster splits one stored
    /// event into. It is 0 for an event that is not split, and for the first part of one that is.
    /// </summary>
    public int Part { get; init; }

    /// <summary>
    /// Gets the time at which the event was stored.
    /// </summary>
    public required DateTimeOffset Time { get; init; }

    /// <summary>
    /// Gets the source of the event.
    /// </summary>
    public required string Source { get; init; }

    /// <summary>
    /// Gets the subject of the event.
    /// </summary>
    public required string Subject { get; init; }

    /// <summary>
    /// Gets the type of the event.
    /// </summary>
    public required string Type { get; init; }

    /// <summary>
    /// Gets the W3C trace parent the event was stored with, or <see langword="null"/>.
    /// </summary>
    public string? TraceParent { get; init; }

    /// <summary>
    /// Gets the W3C trace state the event was stored with, or <see langword="null"/>.
    /// </summary>
    public string? TraceState { get; init; }

    /// <summary>
    /// Gets the event.
    /// </summary>
    public required TEvent Data { get; init; }
}
