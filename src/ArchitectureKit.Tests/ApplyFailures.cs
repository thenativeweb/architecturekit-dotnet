using System;
using System.Collections.Generic;
using Xunit;

namespace ArchitectureKit.Tests;

// The failures a projection may throw while it applies an event, by name: one of no category, one
// of each category that ends a run rather than being tried again, and one that no projection
// throws on purpose, which .NET tells apart from none of the others. A new exception per call, so
// that a test can tell the failures of two runs apart.
public static class ApplyFailures
{
    // The names, for a theory that combines them with something else.
    public static IReadOnlyList<string> All { get; } = ["without a category", "permanent", "domain", "unexpected"];

    public static TheoryData<string> Names => [.. All];

    public static Exception Of(string failure) => failure switch
    {
        "without a category" => new InvalidOperationException("The shelf is full."),
        "permanent" => new PermanentException("Shelf A is full."),
        "domain" => new DomainException("Shelf A is full."),
        "unexpected" => new NullReferenceException(),
        _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, "The failure is unknown."),
    };
}
