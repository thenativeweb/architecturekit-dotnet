using System.Collections.Generic;

namespace ArchitectureKit.AspNetCore;

// Names a value of a body in a message, by its path, the way Go names it: with a dot between the
// names of members and the indexes of items, such as 'items.0.bookId', in quotes, or as the body, if
// the path is empty. A name that holds a dot, or is empty, is joined the same way.
internal static class Subject
{
    public static string Of(IReadOnlyList<string> names) =>
        names.Count == 0 ? "the body" : $"the field {Quoted.Of(string.Join('.', names))}";

    // Starts a message that starts with a subject, such as "the body must be an object.", with a
    // capital letter.
    public static string Sentence(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}
