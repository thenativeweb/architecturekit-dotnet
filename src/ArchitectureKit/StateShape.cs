using System;
using System.Collections.Generic;
using System.Linq;

namespace ArchitectureKit;

// Describes how a state is built, as far as that can be seen from outside, since the rules
// themselves cannot be compared. Two states of the same type on the same subject have to be built
// alike to share a cached state; if they are not, they are two different states, which need two
// different types.
//
// It holds the state it was built from, so that two shapes of the very same state are alike
// without comparing anything, and a copy of the initial value, since the cache keeps the shape for
// as long as the cached state. The event types are sorted, since the order in which the rules were
// defined does not matter.
internal sealed class StateShape(
    object source,
    object? initial,
    IReadOnlyList<string> ruleTypes,
    IReadOnlyList<string> ignoredTypes,
    IReadOnlyList<string> upcastTypes,
    string? fromLatest)
{
    public object Source { get; } = source;

    public object? Initial { get; } = initial;

    public IReadOnlyList<string> RuleTypes { get; } = ruleTypes;

    public IReadOnlyList<string> IgnoredTypes { get; } = ignoredTypes;

    public IReadOnlyList<string> UpcastTypes { get; } = upcastTypes;

    public string? FromLatest { get; } = fromLatest;

    // Tells whether two shapes describe states that are built alike. Of two different states, the
    // initial values are compared as Sameness compares them, so that an initial value is the same
    // as itself even if it holds a delegate.
    public bool IsAlike(StateShape other)
    {
        if (ReferenceEquals(Source, other.Source))
        {
            return true;
        }

        return Sameness.IsSame(Initial, other.Initial) &&
            RuleTypes.SequenceEqual(other.RuleTypes, StringComparer.Ordinal) &&
            IgnoredTypes.SequenceEqual(other.IgnoredTypes, StringComparer.Ordinal) &&
            UpcastTypes.SequenceEqual(other.UpcastTypes, StringComparer.Ordinal) &&
            string.Equals(FromLatest, other.FromLatest, StringComparison.Ordinal);
    }
}
