using System.Text.Json;

namespace ArchitectureKit.AspNetCore;

// A failure that the kit finds in a body itself, which decoding reports otherwise or not at all:
// where it is in the body, at a name or at a value, and what is wrong.
internal sealed record FoundFailure(long Offset, string Text)
{
    // The exception holds an exception of System.Text.Json that says the same, and points to the same
    // place, as the exception of decoding does for any other failure, so that every failure of
    // decoding can be inspected alike.
    public MalformedRequestException ToException(byte[] body, JsonReaderOptions readerOptions)
    {
        var text = Subject.Sentence(Text);
        var (lineNumber, bytePositionInLine) = JsonPlaces.PositionOf(body, Offset);
        var path = JsonPlaces.PathAt(body, Offset, readerOptions);

        return new MalformedRequestException(text, new JsonException(text, path, lineNumber, bytePositionInLine));
    }
}
