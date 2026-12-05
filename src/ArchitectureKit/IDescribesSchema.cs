using System.Text.Json.Nodes;

namespace ArchitectureKit;

/// <summary>
/// A type that describes the JSON it is written as with a schema of its own, rather than with
/// the one the kit derives from its structure. The kit uses the own schema of an event for its
/// registration with the database, and the own schema of the type of a property wherever the type
/// appears, also in a collection, in a dictionary, and as a nullable value.
/// </summary>
/// <remarks>
/// <para>
/// An own schema can describe more than a derived one, for example a pattern for a string, or
/// what a converter of the type writes, which the kit can not derive. It is used as it is, so it
/// has to describe exactly what is written for the type.
/// </para>
/// <para>
/// A class that derives from a type with an own schema inherits it, but the inherited schema
/// describes the base class alone, while the derived class is written with its properties as well.
/// So the kit refuses a type that has its own schema only from a base class: implement the schema
/// again in the derived class, or use composition instead of inheritance.
/// </para>
/// <para>
/// An own schema can start from the derived one, since <see cref="Schemas.Derive{T}"/> does not
/// use the own schema of the type it is called for.
/// </para>
/// </remarks>
public interface IDescribesSchema
{
    /// <summary>
    /// Gets the JSON schema of the type. The kit copies it before using it, so it may be the same
    /// instance every time.
    /// </summary>
    static abstract JsonObject Schema { get; }
}
