using System;
using System.Text.Json.Nodes;

namespace ArchitectureKit;

/// <summary>
/// The schema of an event type, for its registration with the database, which then checks every
/// event of the type against it.
/// </summary>
/// <remarks>
/// Two schemas are equal if they belong to the same event type and hold the same JSON.
/// </remarks>
/// <param name="EventType">The event type the schema belongs to.</param>
/// <param name="Schema">The JSON schema of the data of the events of the type.</param>
public sealed record EventSchema(string EventType, JsonObject Schema)
{
    // A record compares a JsonObject by reference, so two schemas derived alike, or the schemas of
    // a state, which it copies whenever they are read, would never be equal. So the schemas are
    // compared by their JSON, as an UpcastEvent compares its data.
    /// <inheritdoc/>
    public bool Equals(EventSchema? other) =>
        other is not null
        && string.Equals(EventType, other.EventType, StringComparison.Ordinal)
        && JsonNode.DeepEquals(Schema, other.Schema);

    // The schema is left out, since it can be changed, which would change the hash code of a schema
    // that is a key of a dictionary. Equal schemas have equal hash codes all the same.
    /// <inheritdoc/>
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(EventType);

    /// <summary>
    /// Returns the schema of the event type <typeparamref name="TEvent"/>: its own schema, if it
    /// implements <see cref="IDescribesSchema"/>, and the derived one otherwise (see
    /// <see cref="Schemas.Derive{T}"/>).
    /// </summary>
    /// <remarks>
    /// An event type whose schema cannot be derived is a programming error, and so is one that
    /// has its own schema only from a base class, since that schema describes the base class
    /// alone. The exception names the event type and says how to resolve it.
    /// </remarks>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <returns>The schema of the event type, which belongs to the caller.</returns>
    /// <exception cref="InvalidOperationException">The schema of <typeparamref name="TEvent"/> cannot be derived.</exception>
    public static EventSchema Of<TEvent>() where TEvent : IEvent<TEvent>
    {
        var eventType = TEvent.EventType;
        var type = typeof(TEvent);

        try
        {
            return new EventSchema(eventType, SchemaDeriver.DeriveOwnSchemaOrStructure(type));
        }
        catch (SchemaRefusal refusal)
        {
            throw new InvalidOperationException(
                refusal.Describe($"The schema of the event type '{eventType}' cannot be derived from '{TypeNames.Of(type)}'"),
                refusal.InnerException);
        }
    }
}
