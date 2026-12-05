using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace ArchitectureKit.Tests;

// Compares schemas as the Go port does: the order of the keys of an object does not matter, while
// the order of the items of an array does, since it is the order of the required properties.
// Both sides are written with sorted keys, so that a failing comparison shows a readable diff.
public static class SchemaAssert
{
    public static void Equal(string expected, JsonNode? actual)
    {
        Assert.Equal(Normalize(JsonNode.Parse(expected)), Normalize(actual));
    }

    private static string Normalize(JsonNode? node) => node switch
    {
        null => "null",
        JsonObject jsonObject => "{" + string.Join(",", jsonObject
            .OrderBy(property => property.Key, StringComparer.Ordinal)
            .Select(property => JsonSerializer.Serialize(property.Key) + ":" + Normalize(property.Value))) + "}",
        JsonArray jsonArray => "[" + string.Join(",", jsonArray.Select(Normalize)) + "]",
        _ => node.ToJsonString(),
    };
}
