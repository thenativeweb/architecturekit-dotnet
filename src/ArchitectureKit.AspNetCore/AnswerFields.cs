using System;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace ArchitectureKit.AspNetCore;

// Encodes the fields that a command adds to its answer, next to the revision. They are JSON of the
// application, so they are encoded with its options and its type resolvers, as every other answer
// of the application is, while the revision is a key of the kit. Fields that cannot be used are a
// mistake of the application, which an InvalidOperationException says, whatever the exception of
// the encoding was, since its status belongs to the encoding, and not to the request.
internal static class AnswerFields
{
    private const string RevisionKey = "revision";

    // Returns the fields, or null if there are none.
    public static JsonElement? Encode(HttpContext httpContext, object? value)
    {
        if (value is null)
        {
            return null;
        }

        // A task is refused here, where the fields of a synchronous and of an asynchronous function
        // meet. A synchronous function returns one when it is not asynchronous itself, and so
        // binds to the synchronous adding, while an asynchronous one returns one when it forgets
        // to await it, so the message names the shape of the function that awaits.
        if (TaskType.Is(value.GetType()))
        {
            throw new InvalidOperationException("The fields of the answer to a command must not be a task, which would not be awaited; await it in a function that takes the token of the request, as async (handled, cancellationToken) does.");
        }

        if (HttpResultType.Is(value.GetType()))
        {
            throw new InvalidOperationException("The fields of the answer to a command must not be an IResult, which would be encoded rather than executed; for an answer of your own, handle the command with HttpApi.HandleAsync in a handler of your own.");
        }

        // The fields are encoded by their type at runtime, as ASP.NET Core encodes an object that a
        // handler returns, since their declared type is object. They are encoded in full before
        // anything is written, so that fields that cannot be used still get an answer of their own.
        byte[] encoded;
        try
        {
            encoded = ApplicationJson.Encode(httpContext, value);
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException("The fields of the answer to a command could not be encoded.", exception);
        }

        using var document = JsonDocument.Parse(encoded);
        var fields = document.RootElement;

        // A value that encodes to null, such as one with a converter of its own, adds nothing, as
        // null does.
        if (fields.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (fields.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException($"The fields of the answer to a command must be a JSON object, not {Encoding.UTF8.GetString(encoded)}.");
        }

        // The key is compared as JSON compares keys, exactly, so that a field named Revision under
        // a naming policy of the application is a field of its own.
        if (fields.TryGetProperty(RevisionKey, out _))
        {
            throw new InvalidOperationException("The fields of the answer to a command must not contain a revision, which the kit adds itself.");
        }

        return fields.Clone();
    }
}
