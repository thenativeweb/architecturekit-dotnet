using System.Text;

namespace ArchitectureKit.AspNetCore;

// The hash FNV-1a with 64 bits, over the UTF-8 bytes of a text, which every language of the kit
// builds the tag of an answer with. .NET has no implementation of it, and it is short enough to
// write down.
internal static class Fnv1a64
{
    private const ulong OffsetBasis = 14695981039346656037;

    private const ulong Prime = 1099511628211;

    public static ulong Of(string text)
    {
        var hash = OffsetBasis;
        foreach (var value in Encoding.UTF8.GetBytes(text))
        {
            hash = unchecked((hash ^ value) * Prime);
        }

        return hash;
    }
}
