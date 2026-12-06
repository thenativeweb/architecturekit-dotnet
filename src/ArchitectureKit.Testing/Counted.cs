namespace ArchitectureKit.Testing;

// Writes a count with a noun for a message, such as '1 event' or '2 events'.
internal static class Counted
{
    public static string Of(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
}
