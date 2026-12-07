using System;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace ArchitectureKit.AspNetCore;

// The tag of a revisioned answer, and whether a caller holds it already, as in every other language
// of the kit.
internal static class EntityTags
{
    // Ties the revision to the resource it describes and to the query that was asked. Every query
    // over the same view shares its revision, so a tag that held nothing else would match across
    // resources and across callers, and a caller that sent a tag it got elsewhere would be told,
    // wrongly, that nothing had changed. It returns no tag for a view that has seen nothing, and for
    // a query that cannot be written down (see Spelling).
    public static string? Of(HttpContext httpContext, string? revision, object? query, Func<HttpContext, string>? varies)
    {
        if (string.IsNullOrEmpty(revision))
        {
            return null;
        }

        var spelledQuery = Spelling.Of(query);
        if (spelledQuery is null)
        {
            return null;
        }

        var queryString = httpContext.Request.QueryString.Value ?? "";
        var resource = new StringBuilder()
            .Append(httpContext.Request.PathBase.Value)
            .Append(httpContext.Request.Path.Value)
            .Append('?')
            .Append(queryString.StartsWith('?') ? queryString[1..] : queryString)
            .Append('\0')
            .Append(spelledQuery);

        if (varies is not null)
        {
            resource.Append('\0').Append(varies(httpContext));
        }

        return string.Create(CultureInfo.InvariantCulture, $"\"{revision}-{Fnv1a64.Of(resource.ToString()):x}\"");
    }

    // Reports whether the If-None-Match header of the request names the tag, compared the way HTTP
    // has it for this header (RFC 9110, 13.1.2). The header holds a list of tags, separated by
    // commas, which may be spread over several lines, or *, which names every tag. The comparison is
    // weak, so W/"a" names "a" as well: a proxy that compresses an answer marks its tag as weak,
    // since the bytes are no longer the same, and the caller then sends it back that way. A tag can
    // contain a comma, but no quote, so the list is read from quote to quote rather than split at
    // the commas, which EntityTagHeaderValue does not, and anything else ends the list.
    public static bool AreHeldBy(HttpContext httpContext, string tag)
    {
        var list = httpContext.Request.Headers.IfNoneMatch.ToString().AsSpan();

        while (true)
        {
            list = list.TrimStart(" \t,");
            if (list.StartsWith('*'))
            {
                return true;
            }

            if (list.StartsWith("W/", StringComparison.Ordinal))
            {
                list = list[2..];
            }

            if (!list.StartsWith('"'))
            {
                return false;
            }

            list = list[1..];
            var end = list.IndexOf('"');
            if (end < 0)
            {
                return false;
            }

            if (tag.Length == end + 2 && tag[0] == '"' && tag[^1] == '"' && list[..end].SequenceEqual(tag.AsSpan(1, end)))
            {
                return true;
            }

            list = list[(end + 1)..];
        }
    }
}
