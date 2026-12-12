using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using EventSourcingDb.Types;

namespace ArchitectureKit.Testing;

/// <summary>
/// Creates events as the database stores them, for the tests of states with
/// <see cref="State{TState}.ReplayStored"/> and of deciders with
/// <see cref="Fixture.GivenStored"/>, and envelopes as a projection hands them to a view, for the
/// tests of views.
/// </summary>
/// <remarks>
/// Every event has the source <c>https://architecturekit.test</c>, an empty hash, and no
/// signature. Its time is the Unix epoch, unless <see cref="EventsAt"/> gives it another one. Its
/// data is written as JSON as the store writes it.
/// </remarks>
public static class Stored
{
    private const string Source = "https://architecturekit.test";

    /// <summary>
    /// Creates an event as the database stores it.
    /// </summary>
    /// <param name="subject">The subject of the event.</param>
    /// <param name="eventId">The ID of the event.</param>
    /// <param name="event">The event, whose data is written as JSON as the store writes it.</param>
    /// <returns>The event as the database stores it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subject"/>, <paramref name="eventId"/>, or <paramref name="event"/> is null.</exception>
    /// <exception cref="ArgumentException">The data of <paramref name="event"/> cannot be written as JSON.</exception>
    /// <exception cref="PermanentException">The type of <paramref name="event"/> declares no event type of its own, or one that is null or empty.</exception>
    public static Event Event(string subject, string eventId, IEvent @event)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(eventId);
        ArgumentNullException.ThrowIfNull(@event);

        return EventAt(subject, eventId, DateTimeOffset.UnixEpoch, @event);
    }

    /// <summary>
    /// Creates an event as the database stores it, with the given type and data, for an event of a
    /// type that has no class any more, such as the older type of an upcaster.
    /// </summary>
    /// <param name="subject">The subject of the event.</param>
    /// <param name="eventId">The ID of the event.</param>
    /// <param name="type">The type of the event.</param>
    /// <param name="data">The data of the event.</param>
    /// <returns>The event as the database stores it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subject"/>, <paramref name="eventId"/>, <paramref name="type"/>, or <paramref name="data"/> is null.</exception>
    public static Event Event(string subject, string eventId, string type, JsonNode data)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(eventId);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(data);

        return EventSourcingDbModelFactory.Event(eventId, DateTimeOffset.UnixEpoch, Source, subject, type, JsonSerializer.SerializeToElement(data));
    }

    /// <summary>
    /// Creates events of the same subject as the database stores them, numbered from 0, as the
    /// database numbers the events of a new database.
    /// </summary>
    /// <param name="subject">The subject of the events.</param>
    /// <param name="events">The events, whose data is written as JSON as the store writes it.</param>
    /// <returns>The events as the database stores them.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subject"/> or <paramref name="events"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="events"/> hold an event that is null, or one whose data cannot be written as JSON.</exception>
    /// <exception cref="PermanentException"><paramref name="events"/> hold an event whose type declares no event type of its own, or one that is null or empty.</exception>
    public static IReadOnlyList<Event> Events(string subject, params IEnumerable<IEvent> events)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(events);

        return Numbered(subject, 0, DateTimeOffset.UnixEpoch, TimeSpan.Zero, Checked(events));
    }

    /// <summary>
    /// Creates events of the same subject as the database stores them, as it continues a history:
    /// numbered from the given ID on, and written a minute apart from the given time on. Use it
    /// where something reads the time of an event, or where the events of several subjects have to
    /// follow one another, as they do in the database.
    /// </summary>
    /// <param name="subject">The subject of the events.</param>
    /// <param name="firstId">The ID of the first event.</param>
    /// <param name="at">The time of the first event.</param>
    /// <param name="events">The events, whose data is written as JSON as the store writes it.</param>
    /// <returns>The events as the database stores them.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subject"/> or <paramref name="events"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="firstId"/> is negative, or the events need IDs beyond the largest revision.</exception>
    /// <exception cref="ArgumentException"><paramref name="events"/> hold an event that is null, or one whose data cannot be written as JSON.</exception>
    /// <exception cref="PermanentException"><paramref name="events"/> hold an event whose type declares no event type of its own, or one that is null or empty.</exception>
    public static IReadOnlyList<Event> EventsAt(string subject, long firstId, DateTimeOffset at, params IEnumerable<IEvent> events)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentOutOfRangeException.ThrowIfNegative(firstId);

        var checkedEvents = Checked(events);

        // The largest revision is the largest long, so the IDs fit as long as the last one does,
        // which is computed without overflowing.
        if (checkedEvents.Count > 0 && checkedEvents.Count - 1 > long.MaxValue - firstId)
        {
            var lastId = (ulong)firstId + (ulong)(checkedEvents.Count - 1);

            throw new ArgumentOutOfRangeException(
                nameof(firstId),
                firstId,
                $"The events need IDs up to {lastId.ToString(CultureInfo.InvariantCulture)}, which is beyond the largest revision.");
        }

        return Numbered(subject, firstId, at, TimeSpan.FromMinutes(1), checkedEvents);
    }

    /// <summary>
    /// Wraps an event in an envelope, as a projection hands it to a view, for a test that applies
    /// an event to a view directly.
    /// </summary>
    /// <remarks>
    /// The envelope has the part 0, and no trace. Its data is the given event itself, not written
    /// as JSON and read back.
    /// </remarks>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <param name="subject">The subject of the event.</param>
    /// <param name="eventId">The ID of the event, which has to be a revision.</param>
    /// <param name="data">The event.</param>
    /// <returns>The envelope.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subject"/>, <paramref name="eventId"/>, or <paramref name="data"/> is null.</exception>
    /// <exception cref="NotARevisionException"><paramref name="eventId"/> is not a revision.</exception>
    public static Envelope<TEvent> Envelope<TEvent>(string subject, string eventId, TEvent data) where TEvent : IEvent<TEvent>
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(eventId);
        ArgumentNullException.ThrowIfNull(data);

        // An envelope from a projection always has a revision for its ID, which a view compares, so
        // an envelope of a test has one as well.
        _ = Revision.Parse(eventId);

        return new Envelope<TEvent>
        {
            Id = eventId,
            Time = DateTimeOffset.UnixEpoch,
            Source = Source,
            Subject = subject,
            Type = TEvent.EventType,
            Data = data,
        };
    }

    private static IReadOnlyList<IEvent> Checked(IEnumerable<IEvent> events)
    {
        var checkedEvents = events.ToArray();
        if (checkedEvents.Any(@event => @event is null))
        {
            throw new ArgumentException("The events hold an event that is null.", nameof(events));
        }

        return checkedEvents;
    }

    private static Event[] Numbered(string subject, long firstId, DateTimeOffset at, TimeSpan apart, IReadOnlyList<IEvent> events)
    {
        var stored = new Event[events.Count];
        for (var index = 0; index < events.Count; index++)
        {
            var eventId = (firstId + index).ToString(CultureInfo.InvariantCulture);
            stored[index] = EventAt(subject, eventId, at + (apart * index), events[index]);
        }

        return stored;
    }

    private static Event EventAt(string subject, string eventId, DateTimeOffset time, IEvent @event)
    {
        var eventType = EventTypes.Of(@event);

        JsonElement data;
        try
        {
            data = DecidedEvents.DataOf(@event);
        }
        catch (Exception exception)
        {
            // A typed event whose data cannot be written would never reach a database either, so
            // this is a mistake in the test itself.
            throw new ArgumentException($"The data of an event of the type '{eventType}' cannot be written as JSON.", nameof(@event), exception);
        }

        return EventSourcingDbModelFactory.Event(eventId, time, Source, subject, eventType, data);
    }
}
