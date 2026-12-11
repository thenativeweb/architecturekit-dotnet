using System;
using Microsoft.AspNetCore.Http;

namespace ArchitectureKit.AspNetCore;

// Tells whether a type is an IResult of ASP.NET Core, such as the one of Results.NotFound or of
// TypedResults.Created, which an answer must not be: ASP.NET Core executes one that a handler
// returns, so that it sets the status and writes the body, while the kit encodes what it gets as
// JSON, which would answer with 200 and the internals of the result. It is refused rather than
// executed, since executing it would pass by the revision, the tag, and the caching of the kit, and
// answer in a way of its own, while the kit has its exceptions for another status code.
internal static class HttpResultType
{
    public static bool Is(Type type) => typeof(IResult).IsAssignableFrom(type);
}
