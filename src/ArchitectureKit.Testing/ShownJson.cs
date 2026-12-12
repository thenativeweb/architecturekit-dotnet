using System;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace ArchitectureKit.Testing;

// Writes JSON to be shown in the message of a failure. It is shown rather than embedded in HTML,
// so it is written with the relaxed encoder, which leaves letters and the characters of HTML as
// they are, to keep it readable, as the JSON of a precondition is (see Precondition). It still
// escapes characters outside the Basic Multilingual Plane, such as emoji, and invisible ones. What
// is compared stays the JSON as the store writes it, so that only the message changes.
internal static class ShownJson
{
    private static readonly JsonSerializerOptions _elementOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // The options of the store, so that an item is shown as data is written, but escaped as little
    // as the data of an event is shown. An item is never stored, though, so it may hold what the
    // store refuses to write into an event, such as a value tuple, whose data is held in fields.
    // Its own resolver leaves out the refusal of the store (see JsonFormat), and the public fields
    // are written as well, so that an item that holds them is shown with what it holds, rather than
    // by a text that may look the same for two items that differ. Private fields are not written,
    // so a value that keeps its data only in them is shown as an empty object.
    public static JsonSerializerOptions ItemOptions { get; } = CreateItemOptions();

    // Writes the data of an event again, which unescapes what the store escaped. Data that cannot be
    // written again is shown as the store wrote it, so that the message never fails in place of the
    // failure it describes. Every failure is caught, since writing fails in more ways than one: an
    // escape of a lone surrogate that a converter wrote raw throws a JsonException, and a runtime
    // that turns off reflection for System.Text.Json throws an InvalidOperationException.
    public static string Of(JsonElement element)
    {
        try
        {
            return JsonSerializer.Serialize(element, _elementOptions);
        }
        catch (Exception)
        {
            return element.GetRawText();
        }
    }

    private static JsonSerializerOptions CreateItemOptions()
    {
        var options = new JsonSerializerOptions(JsonFormat.Options)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
            IncludeFields = true,
        };
        options.MakeReadOnly();

        return options;
    }
}
