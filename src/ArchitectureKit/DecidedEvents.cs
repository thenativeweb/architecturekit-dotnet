using System;
using System.Collections.Generic;
using System.Text.Json;

namespace ArchitectureKit;

// An event a decider returned, with its event type, and with its data written as JSON.
internal readonly record struct EncodedEvent(string Type, JsonElement Data);

// Checks the events a decider returned, and writes their data as JSON, as the store writes them.
// The store uses it before it writes, and so does the fixture of ArchitectureKit.Testing, so that a
// test refuses exactly what the store would refuse, with the same messages, and compares the data
// of the events as the store writes them.
internal static class DecidedEvents
{
    // An event that is null can neither be checked nor written, and an event the state has no rule
    // for would leave a subject the state cannot read any more, so then none of the events is
    // written, and neither if the data of one of them cannot be written as JSON. All events are
    // checked for null first, then all of them for a rule, and they are encoded last.
    public static IReadOnlyList<EncodedEvent> Encode<TState>(string subject, IReadOnlyList<IEvent> events, State<TState> state)
    {
        for (var index = 0; index < events.Count; index++)
        {
            if (events[index] is null)
            {
                throw new PermanentException($"Refusing to write to the subject {Quoted.Of(subject)}, since the event at index {index} that the decider returned is null.");
            }
        }

        var eventTypes = new List<string>(events.Count);
        foreach (var @event in events)
        {
            var eventType = EventTypes.Of(@event);
            if (!state.HasRule(eventType))
            {
                throw new PermanentException(
                    $"Refusing to write an event of the type {Quoted.Of(eventType)} to the subject {Quoted.Of(subject)}, since the state of the decider has no rule for it and could not read the subject any more.");
            }

            eventTypes.Add(eventType);
        }

        var encoded = new List<EncodedEvent>(events.Count);
        for (var index = 0; index < events.Count; index++)
        {
            encoded.Add(new EncodedEvent(eventTypes[index], Encode(subject, eventTypes[index], events[index])));
        }

        return encoded;
    }

    // Writes the data of an event as JSON. The client would write the data itself, but it reports
    // data it cannot write like a database it cannot reach, which counts as transient, although
    // trying again never helps. Handed over as a JsonElement, the data reaches the database exactly
    // as the kit writes it.
    public static JsonElement Encode(string subject, string eventType, IEvent @event)
    {
        try
        {
            return DataOf(@event);
        }
        catch (Exception exception)
        {
            throw new PermanentException(
                $"Refusing to write an event of the type {Quoted.Of(eventType)} to the subject {Quoted.Of(subject)}, since its data cannot be written as JSON.",
                exception)
            {
                HasForeignCause = true,
            };
        }
    }

    // Writes the data of an event as JSON, as the store writes it, by its type at runtime, so that
    // an event handed over as IEvent is written with all of its properties.
    public static JsonElement DataOf(IEvent @event) => JsonSerializer.SerializeToElement(@event, @event.GetType(), JsonFormat.Options);
}
