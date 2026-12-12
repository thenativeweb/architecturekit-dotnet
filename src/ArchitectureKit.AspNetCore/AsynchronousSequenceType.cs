using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace ArchitectureKit.AspNetCore;

// Tells whether a type is an asynchronous sequence, which the result of a query must not be:
// System.Text.Json writes one only into a stream, while the kit encodes the result in full before
// anything is written, so that a plain one fails when it is encoded, and one that is configured,
// as CA2007 asks for, would be encoded as an empty object. It is refused rather than collected, so
// that the application decides how much of it to read, and does so before it answers.
//
// Every type that is one counts, not only the interface, since System.Text.Json writes every such
// type only into a stream, and the result behind a declared type of object is the type of an
// iterator. A configured one counts as a task for the fields of the answer to a command (see
// TaskType), so the result of a query checks for a sequence first, to refuse it with its own text.
internal static class AsynchronousSequenceType
{
    public static bool Is(Type type) =>
        IsSequence(type) ||
        type.GetInterfaces().Any(IsSequence) ||
        (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ConfiguredCancelableAsyncEnumerable<>));

    private static bool IsSequence(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>);
}
