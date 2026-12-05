using System;

namespace ArchitectureKit;

// The reason why a schema can not be derived, as it is found deep within the derivation. It is
// thrown rather than returned, since it ends the whole derivation, and it is turned into the
// exception the caller sees by the entry point, which alone knows how to name what was asked for.
//
// A refusal is about a type at a property, such as a recursive type, or about a property alone,
// such as one with a converter of its own. The predicate completes a sentence about it, such as
// "is recursive", and the hint, if there is one, says how to resolve it.
internal sealed class SchemaRefusal(Type? type, string? path, string predicate, string? hint, Exception? innerException = null)
    : Exception(predicate, innerException)
{
    // The statement says what can not be derived, such as "The schema of 'Order' cannot be
    // derived", and the refusal adds why.
    public string Describe(string statement)
    {
        var refused = (type, path) switch
        {
            ({ } refusedType, { } refusedPath) => $"its property '{refusedPath}' uses the type '{TypeNames.Of(refusedType)}', which",
            ({ } refusedType, null) => $"'{TypeNames.Of(refusedType)}'",
            _ => $"its property '{path}'",
        };
        // The predicate is the message of the refusal, so that it is not kept twice.
        var description = $"{statement}, since {refused} {Message}.";

        return hint is null ? description : $"{description} {hint}";
    }
}
