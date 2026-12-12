using System.Text.Encodings.Web;
using System.Text.Json;

namespace ArchitectureKit.Testing;

// Writes JSON to be shown in the message of a failure. It is shown rather than embedded in HTML,
// so it is escaped no more than JSON requires, to keep it readable, as the JSON of a precondition
// is (see Precondition). What is compared stays the JSON as the store writes it, so that only the
// message changes.
internal static class ShownJson
{
    private static readonly JsonSerializerOptions _elementOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // The options of the store, so that an item is shown as it is written, but escaped as little
    // as the data of an event is shown.
    public static JsonSerializerOptions ItemOptions { get; } = CreateItemOptions();

    // Writes the data of an event again, which unescapes what the store escaped.
    public static string Of(JsonElement element) => JsonSerializer.Serialize(element, _elementOptions);

    private static JsonSerializerOptions CreateItemOptions()
    {
        var options = new JsonSerializerOptions(JsonFormat.Options)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        options.MakeReadOnly();

        return options;
    }
}
