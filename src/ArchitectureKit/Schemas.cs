using System;
using System.Text.Json.Nodes;

namespace ArchitectureKit;

/// <summary>
/// Derives JSON schemas from types.
/// </summary>
public static class Schemas
{
    /// <summary>
    /// Derives the JSON schema of what the kit writes for a value of the type
    /// <typeparamref name="T"/>, so that the database can check the events of a type that has no
    /// schema of its own.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The schema describes an object with exactly the properties that are written, and requires
    /// all of them, except a property that is left out when it is null or has its default value.
    /// A property may be null only if its type is declared as nullable, or if the code that
    /// declares it has no nullable context.
    /// </para>
    /// <para>
    /// The rules are fixed, since a registered schema cannot be changed. Still, reordering the
    /// properties of a type changes the order of the required properties, and so the schema.
    /// </para>
    /// <para>
    /// EventSourcingDB up to version 1.2 reads every number in the data of an event as a double,
    /// which holds an integer exactly only if its magnitude is at most 2^53-1, and a decimal only
    /// approximately. A larger integer is stored changed, without an error, and one close to the
    /// largest long or ulong may end up beyond the range of its type, so that the event cannot be
    /// read back any more. EventSourcingDB 1.3 keeps numbers exact, but events written before stay
    /// as they are. To keep such a number exact with an older database, write it as text with
    /// <see cref="System.Text.Json.Serialization.JsonNumberHandlingAttribute"/>.
    /// </para>
    /// <para>
    /// The own schema of <typeparamref name="T"/>, if it has one, is not used, so that an own
    /// schema can start from the derived one. Own schemas of the types of its properties are used.
    /// </para>
    /// <para>
    /// A type whose schema cannot be derived is a programming error, for example a recursive
    /// type, a type with a converter of its own, a polymorphic type, an interface, or a
    /// <see cref="DateTime"/>, which may be written without an offset. The exception names the
    /// type and the property, and says how to resolve it.
    /// </para>
    /// </remarks>
    /// <typeparam name="T">The type to derive the schema of.</typeparam>
    /// <returns>The schema, which belongs to the caller.</returns>
    /// <exception cref="InvalidOperationException">The schema of <typeparamref name="T"/> cannot be derived.</exception>
    public static JsonObject Derive<T>()
    {
        var type = typeof(T);

        try
        {
            return SchemaDeriver.DeriveStructure(type);
        }
        catch (SchemaRefusal refusal)
        {
            throw new InvalidOperationException(refusal.Describe($"The schema of '{TypeNames.Of(type)}' cannot be derived"), refusal.InnerException);
        }
    }
}
