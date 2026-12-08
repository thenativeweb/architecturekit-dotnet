using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Unicode;

namespace ArchitectureKit.AspNetCore;

// Reads a body as JSON text, without decoding it into a value, and refuses a body without any value,
// JSON that is invalid, a name that occurs twice in an object, and data after the value, whichever
// comes first. Go checks the whole body this way before it decodes anything, so a mistake in the
// JSON comes first, wherever it is.
internal static class JsonSyntax
{
    private const string InvalidJson = "The body is not valid JSON.";

    public static void Check(byte[] body, JsonReaderOptions readerOptions)
    {
        var reader = new Utf8JsonReader(body, readerOptions);

        // The names that the objects around the next token hold so far, those of the innermost one
        // on top.
        var names = new Stack<HashSet<string>>();
        var isComplete = false;

        // A name that occurs twice is found by the kit, where it is, while invalid text in a string
        // is a failure of the JSON text as a whole.
        FoundFailure? twice = null;
        string? failure = null;

        try
        {
            while (twice is null && failure is null && reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                        names.Push(new HashSet<string>(StringComparer.Ordinal));
                        break;
                    case JsonTokenType.EndObject:
                        names.Pop();
                        break;
                    case JsonTokenType.PropertyName:
                        // A name is compared as it reads, with its escapes resolved, so that a name
                        // spelled with an escape is the same as one spelled without. Reading it
                        // refuses a name that is no text, as for a string below. The reader hands
                        // back null for the token null only.
                        var name = reader.GetString() ?? "";
                        if (!names.Peek().Add(name))
                        {
                            twice = new FoundFailure(reader.TokenStartIndex, $"The field {Quoted.Of(name)} occurs twice.");
                        }

                        break;
                    case JsonTokenType.String:
                        // JSON is UTF-8, and a string holds characters only, which the reader does
                        // not check before the text of a string is read. A string without escapes
                        // is checked without reading it, while one with escapes is read, which
                        // refuses a lone surrogate with an InvalidOperationException.
                        if (reader.ValueIsEscaped)
                        {
                            _ = reader.GetString();
                        }
                        else if (!Utf8.IsValid(reader.ValueSpan))
                        {
                            failure = InvalidJson;
                        }

                        break;
                }

                isComplete = reader.CurrentDepth == 0 && reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray);
            }
        }
        catch (JsonException exception)
        {
            throw new MalformedRequestException(TextOfFailure(body, isComplete), exception);
        }
        catch (InvalidOperationException exception)
        {
            throw new MalformedRequestException(InvalidJson, exception);
        }

        if (twice is not null)
        {
            throw twice.ToException(body, readerOptions);
        }

        if (failure is not null)
        {
            throw new MalformedRequestException(failure);
        }
    }

    private static string TextOfFailure(byte[] body, bool isComplete)
    {
        if (isComplete)
        {
            return "The body holds data after the JSON value.";
        }

        return StrictJson.IsWhitespace(body) ? "The body is empty." : InvalidJson;
    }
}
