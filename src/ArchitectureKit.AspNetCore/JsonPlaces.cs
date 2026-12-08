using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace ArchitectureKit.AspNetCore;

// Names a place in a body as System.Text.Json does: by a path, such as $.items[1].bookId, and by a
// position, as a line and a position in that line, both counted from 0. The kit reads both from the
// exceptions of System.Text.Json, and writes both for the failures that it finds itself, so that
// they can be told apart from neither.
internal static class JsonPlaces
{
    // The characters for which System.Text.Json writes a name in brackets rather than after a dot.
    public static readonly SearchValues<char> SpecialCharacters =
        SearchValues.Create(". '/\"[]()\t\n\r\f\b\\" + (char)0x85 + (char)0x2028 + (char)0x2029);

    // Returns the position in the body that the exception points to, or null if it points nowhere.
    public static long? OffsetOf(byte[] body, JsonException exception)
    {
        if (exception.LineNumber is not { } lineNumber || exception.BytePositionInLine is not { } bytePositionInLine)
        {
            return null;
        }

        var lineStart = 0;
        for (var line = 0L; line < lineNumber; line++)
        {
            var lineEnd = body.AsSpan(lineStart).IndexOf((byte)'\n');
            if (lineEnd < 0)
            {
                return null;
            }

            lineStart += lineEnd + 1;
        }

        return lineStart + bytePositionInLine;
    }

    // Returns the line and the position in that line of a position in the body, the other way
    // round than OffsetOf.
    public static (long LineNumber, long BytePositionInLine) PositionOf(byte[] body, long offset)
    {
        var before = body.AsSpan(0, (int)offset);
        var lineNumber = before.Count((byte)'\n');
        var lineStart = before.LastIndexOf((byte)'\n') + 1;

        return (lineNumber, offset - lineStart);
    }

    // Returns the path of the token that starts at the given position in the body: the path of the
    // name for a name, and the path of the value for a value, also for an object or an array, whose
    // own names and items are below it. The body is read again for it, since only a failure needs
    // a path, and the kit reads a body for a failure that it finds itself only once at most.
    public static string PathAt(byte[] body, long offset, JsonReaderOptions readerOptions)
    {
        var reader = new Utf8JsonReader(body, readerOptions);
        var containers = new Stack<Container>();

        while (reader.Read())
        {
            if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray)
            {
                containers.Pop();
                continue;
            }

            if (reader.TokenType == JsonTokenType.PropertyName)
            {
                // The reader hands back null for the token null only.
                containers.Peek().Segment = reader.GetString() ?? "";
            }
            else if (containers.TryPeek(out var container) && container.IsArray)
            {
                container.Index++;
                container.Segment = container.Index.ToString(CultureInfo.InvariantCulture);
            }

            if (reader.TokenStartIndex == offset)
            {
                return PathOf(containers.Reverse());
            }

            if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            {
                containers.Push(new Container(reader.TokenType == JsonTokenType.StartArray));
            }
        }

        throw new ArgumentOutOfRangeException(nameof(offset), offset, "No token of the body starts at the position.");
    }

    private static string PathOf(IEnumerable<Container> containers)
    {
        var path = new StringBuilder("$");
        foreach (var container in containers)
        {
            if (container.IsArray)
            {
                path.Append('[').Append(container.Segment).Append(']');
            }
            else if (container.Segment.AsSpan().IndexOfAny(SpecialCharacters) < 0)
            {
                path.Append('.').Append(container.Segment);
            }
            else
            {
                path.Append("['").Append(AsWrittenInBrackets(container.Segment)).Append("']");
            }
        }

        return path.ToString();
    }

    // Escapes a backslash and a quote in a name, as System.Text.Json does in brackets as of .NET 11,
    // so that the name can be told from the end of the brackets.
    public static string Escaped(string name) =>
        name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);

    // System.Text.Json writes a backslash and a quote in a name in brackets as they are before
    // .NET 11. The package is built for every version of .NET, which runs it with the
    // System.Text.Json of that version.
    private static string AsWrittenInBrackets(string name)
    {
#if NET11_0_OR_GREATER
        return Escaped(name);
#else
        return name;
#endif
    }

    // An object or an array around a token, and the name or the index of its current value.
    private sealed class Container(bool isArray)
    {
        public bool IsArray { get; } = isArray;

        public int Index { get; set; } = -1;

        public string Segment { get; set; } = "";
    }
}
