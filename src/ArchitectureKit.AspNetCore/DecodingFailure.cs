using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace ArchitectureKit.AspNetCore;

// Says what is wrong with a body that System.Text.Json failed to decode, in words of the kit's own
// rather than in those of System.Text.Json, which name the types of .NET and positions in the body,
// such as "The JSON value could not be converted to System.Int32. Path: $.quantity | LineNumber: 0",
// which the caller does not know. The exception of a converter of the application's own keeps its
// text, as the error of a type that decodes itself does in Go, and for any other failure that the
// kit has no words for, it says that the value cannot be decoded.
//
// System.Text.Json tells where it failed by a path and a position in the body, so the kit reads the
// body and the metadata along that path, to see what is there, and what belongs there.
internal static class DecodingFailure
{
    // A time as System.Text.Json takes it, which the text for a value that is no such time shows.
    private const string ExampleTime = "2026-10-05T12:00:00Z";

    // The characters for which System.Text.Json writes a name in brackets rather than after a dot.
    private static readonly SearchValues<char> SpecialCharacters =
        SearchValues.Create(". '/\"[]()\t\n\r\f\b\\" + (char)0x85 + (char)0x2028 + (char)0x2029);

    public static MalformedRequestException Describe(JsonException exception, byte[] body, ValueMetadata? root, JsonReaderOptions readerOptions) =>
        new(TextOf(exception, body, root, readerOptions) ?? exception.Message, exception);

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

    // Returns the text of the failure, or null if it is that of a converter of the application's
    // own, which keeps its text.
    private static string? TextOf(JsonException exception, byte[] body, ValueMetadata? root, JsonReaderOptions readerOptions)
    {
        // The body is valid JSON, so a failure to read JSON text comes from a converter that reads
        // text of its own, such as JSON in a string.
        if (exception.InnerException is JsonException)
        {
            return null;
        }

        // A path that leads nowhere in the body, or a position outside of the value that it leads
        // to, is no failure of reading the body either, but one of a converter that reads a value
        // with System.Text.Json, whose path starts at that value, and may even be the path of
        // another value of the body.
        var location = exception.Path is { } path && path.StartsWith('$') ? Follow(body, path, readerOptions) : null;
        var offset = OffsetOf(body, exception);
        if (location is null || offset is null || offset < location.Start || offset > location.End)
        {
            return null;
        }

        var names = location.Path;

        // System.Text.Json fails at a name before it reads the value after it, so it points to the
        // value, or before it, where an unknown name, or the key of a dictionary, does not fit.
        var isAtName = names.Count > 0 && offset <= location.ValueStart;

        var value = root;
        for (var index = 0; index < names.Count; index++)
        {
            if (value is null || !value.IsReadable)
            {
                return value is { DecodesItself: true } ? null : CannotBeDecoded(names);
            }

            var isLast = index == names.Count - 1;

            switch (value.TypeInfo.Kind)
            {
                case JsonTypeInfoKind.Object:
                    var property = value.PropertyNamed(names[index]);
                    if (isLast && isAtName)
                    {
                        // System.Text.Json never fails at the name of a member that the type has,
                        // since two names that fall on it were refused before decoding, so such a
                        // failure is one of a converter, whose path leads to the member by chance.
                        // A type with extension data takes any other name, so it never fails at a
                        // name at all.
                        return property is null ? Subject.Sentence($"the field {Quoted.Of(names[index])} is unknown.") : null;
                    }

                    value = property is null ? null : value.Member(property);
                    break;
                case JsonTypeInfoKind.Dictionary when isLast && isAtName:
                    return TextOfKey(value, names);
                case JsonTypeInfoKind.Dictionary:
                case JsonTypeInfoKind.Enumerable:
                    value = value.Item;
                    break;
                default:
                    return CannotBeDecoded(names);
            }
        }

        if (value is { DecodesItself: true })
        {
            return null;
        }

        // System.Text.Json fails at an object or an array right after its start, where it is of
        // the wrong kind, or at its end, where a member is missing, and anywhere in between only at
        // a value inside, whose path goes on into it, apart from the discriminator of a polymorphic
        // type. So any other path that ends at an object or an array, with a position in between,
        // is one of a converter as well, whose path and position point into its own JSON text, and
        // lead there by chance.
        var isInside = location.Token is JsonTokenType.StartObject or JsonTokenType.StartArray && offset > location.ValueStart + 1 && offset < location.End;
        if (isInside && value?.TypeInfo.PolymorphismOptions is null)
        {
            return null;
        }

        return value is null ? CannotBeDecoded(names) : TextOfValue(value, location);
    }

    // Says why a value does not fit: a member is missing, or it is of another kind than the one
    // that it takes, a number out of the range of its type, one that is no integer for an integer,
    // a string that is no base64 for an array of bytes, one that is no time for a time, or a name
    // that is none of the values of an enum.
    private static string TextOfValue(ValueMetadata value, Location location)
    {
        var names = location.Path;
        var subject = Subject.Of(names);

        // A member without a value of its own is missing, if it is required, or an argument of a
        // constructor without a default value, so the object as a whole does not fit.
        if (location.Token == JsonTokenType.StartObject && value.TypeInfo.Kind == JsonTypeInfoKind.Object && value.IsReadable)
        {
            var missing = value.TypeInfo.Properties.FirstOrDefault(property =>
                property.IsRequired && !location.MemberNames.Any(name => value.PropertyNamed(name) == property));

            if (missing is not null)
            {
                return Subject.Sentence($"{Subject.Of([.. names, missing.Name])} is missing.");
            }
        }

        var numberType = value.Type;
        if (value.Type.IsEnum)
        {
            if (value.EnumNames is { } enumNames)
            {
                return location.Token == JsonTokenType.String
                    ? Subject.Sentence($"{subject} must be one of {string.Join(", ", enumNames.Select(Quoted.Of))}.")
                    : Subject.Sentence($"{subject} must be {ValueMetadata.KindString}.");
            }

            numberType = Enum.GetUnderlyingType(value.Type);
        }

        var kind = value.Kind;
        if (kind is null)
        {
            return CannotBeDecoded(names);
        }

        if (KindOf(location.Token) != kind)
        {
            return Subject.Sentence($"{subject} must be {kind}.");
        }

        if (kind == ValueMetadata.KindNumber && location.Text is { } number)
        {
            return TextOfNumber(subject, numberType, number);
        }

        if (value.Type == typeof(byte[]))
        {
            return Subject.Sentence($"{subject} must be base64.");
        }

        if (ValueMetadata.IsTime(value.Type))
        {
            return Subject.Sentence($"{subject} must be a time such as {Quoted.Of(ExampleTime)}.");
        }

        return CannotBeDecoded(names);
    }

    // Says why a number, written as text, does not fit its type: it is out of range, which a
    // negative number is for unsigned integers, or it is not written as an integer, which
    // System.Text.Json refuses for integers, even for 1.0 or 1e2. A number written as an integer
    // that does not fit is out of range, wherever a double rounds it to, and a floating-point number
    // that does not fit is out of range, whatever it looks like.
    private static string TextOfNumber(string subject, Type numberType, string number)
    {
        var value = double.Parse(number, NumberStyles.Float, CultureInfo.InvariantCulture);
        var isWrittenAsInteger = number.AsSpan().IndexOfAny('.', 'e', 'E') < 0;

        var isInRange = ValueMetadata.IntegerRangeOf(numberType) switch
        {
            (var bits, true) => -Math.ScaleB(1, bits - 1) <= value && value < Math.ScaleB(1, bits - 1),
            (var bits, false) => 0 <= value && value < Math.ScaleB(1, bits),
            null => false,
        };

        return isWrittenAsInteger || !isInRange
            ? Subject.Sentence($"{subject} is out of range.")
            : Subject.Sentence($"{subject} must be an integer.");
    }

    // Says which kind of value the keys of a dictionary have to be, given the names in the path to
    // the member whose key does not fit. A key of a type without words of its own cannot be decoded.
    private static string? TextOfKey(ValueMetadata dictionary, IReadOnlyList<string> names)
    {
        if (dictionary.Key is not { } key)
        {
            return CannotBeDecoded(names);
        }

        if (key.DecodesItself)
        {
            return null;
        }

        var subject = Subject.Of(names.Take(names.Count - 1).ToList());

        if (ValueMetadata.IsNumber(key.Type))
        {
            return Subject.Sentence($"the keys of {subject} must be numbers.");
        }

        if (ValueMetadata.IsTime(key.Type))
        {
            return Subject.Sentence($"the keys of {subject} must be times such as {Quoted.Of(ExampleTime)}.");
        }

        if (key.Type == typeof(bool))
        {
            return Subject.Sentence($"the keys of {subject} must be booleans.");
        }

        return CannotBeDecoded(names);
    }

    private static string CannotBeDecoded(IReadOnlyList<string> names) => Subject.Sentence($"{Subject.Of(names)} cannot be decoded.");

    private static string? KindOf(JsonTokenType token) => token switch
    {
        JsonTokenType.String => ValueMetadata.KindString,
        JsonTokenType.Number => ValueMetadata.KindNumber,
        JsonTokenType.True or JsonTokenType.False => ValueMetadata.KindBoolean,
        JsonTokenType.StartArray => ValueMetadata.KindArray,
        JsonTokenType.StartObject => ValueMetadata.KindObject,
        _ => null,
    };

    // Follows a path that System.Text.Json writes, such as "$.items[0]['shelf.row']", through the
    // body, and returns where the value that it leads to is, or null if it leads nowhere. In
    // brackets, .NET 10 writes a quote in a name as it is, while .NET 11 escapes it with a
    // backslash, so the path alone does not always tell where a name ends. So the names of the
    // members of the body are matched against the path, as System.Text.Json writes them, and the
    // longest one that fits is taken.
    private static Location? Follow(byte[] body, string path, JsonReaderOptions readerOptions)
    {
        var reader = new Utf8JsonReader(body, readerOptions);
        reader.Read();

        var start = reader.TokenStartIndex;
        var names = new List<string>();
        var rest = path.AsSpan(1);

        while (!rest.IsEmpty)
        {
            if (reader.TokenType == JsonTokenType.StartObject)
            {
                var match = default(Utf8JsonReader);
                string? matchName = null;
                var matchLength = 0;

                while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                {
                    var memberStart = reader.TokenStartIndex;

                    // The reader hands back null for the token null only.
                    var name = reader.GetString() ?? "";
                    var length = LengthOfName(rest, name);
                    reader.Read();

                    if (length > matchLength)
                    {
                        match = reader;
                        matchName = name;
                        matchLength = length;
                        start = memberStart;
                    }

                    reader.Skip();
                }

                if (matchName is null)
                {
                    return null;
                }

                reader = match;
                names.Add(matchName);
                rest = rest[matchLength..];
            }
            else if (reader.TokenType == JsonTokenType.StartArray && LengthOfIndex(rest, out var wanted) is > 0 and var length)
            {
                var isFound = false;
                for (var index = 0; !isFound && reader.Read() && reader.TokenType != JsonTokenType.EndArray; index++)
                {
                    start = reader.TokenStartIndex;
                    isFound = index == wanted;

                    if (!isFound)
                    {
                        reader.Skip();
                    }
                }

                if (!isFound)
                {
                    return null;
                }

                names.Add(wanted.ToString(CultureInfo.InvariantCulture));
                rest = rest[length..];
            }
            else
            {
                return null;
            }
        }

        var valueStart = reader.TokenStartIndex;
        var token = reader.TokenType;
        var text = token switch
        {
            JsonTokenType.Number => Encoding.UTF8.GetString(reader.ValueSpan),
            JsonTokenType.String => reader.GetString(),
            _ => null,
        };

        var memberNames = new List<string>();
        if (token == JsonTokenType.StartObject)
        {
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                // The reader hands back null for the token null only.
                memberNames.Add(reader.GetString() ?? "");
                reader.Read();
                reader.Skip();
            }
        }
        else if (token == JsonTokenType.StartArray)
        {
            reader.Skip();
        }

        return new Location(names, start, valueStart, reader.BytesConsumed, token, text, memberNames);
    }

    // Returns the length of the name at the start of the rest of a path, if it is the given one,
    // or 0. System.Text.Json writes a name after a dot, unless it holds a character that would read
    // as part of the path, and else in brackets and quotes.
    private static int LengthOfName(ReadOnlySpan<char> rest, string name)
    {
        var isPlain = name.AsSpan().IndexOfAny(SpecialCharacters) < 0;
        if (isPlain && rest.StartsWith("." + name, StringComparison.Ordinal) && (rest.Length == name.Length + 1 || rest[name.Length + 1] is '.' or '['))
        {
            return name.Length + 1;
        }

        foreach (var written in new[] { name, name.Replace("'", "\\'", StringComparison.Ordinal) })
        {
            var bracketed = $"['{written}']";
            if (rest.StartsWith(bracketed, StringComparison.Ordinal))
            {
                return bracketed.Length;
            }
        }

        return 0;
    }

    // Returns the length of the index of an item at the start of the rest of a path, such as
    // "[0]", and the index, or 0 if there is none.
    private static int LengthOfIndex(ReadOnlySpan<char> rest, out int index)
    {
        index = 0;

        if (!rest.StartsWith("[", StringComparison.Ordinal))
        {
            return 0;
        }

        var end = rest.IndexOf(']');
        if (end < 2 || !int.TryParse(rest[1..end], NumberStyles.None, CultureInfo.InvariantCulture, out index))
        {
            return 0;
        }

        return end + 1;
    }

    // Where a value is in the body: the names in its path, where its member starts, if it is the
    // value of one, where the value starts, and where it ends, with its token, the text of a number
    // or a string, and the names of the members of an object.
    private sealed record Location(
        IReadOnlyList<string> Path,
        long Start,
        long ValueStart,
        long End,
        JsonTokenType Token,
        string? Text,
        IReadOnlyList<string> MemberNames);
}
