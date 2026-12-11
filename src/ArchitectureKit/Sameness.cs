using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ArchitectureKit;

// Tells whether two values are the same, for the state cache, which compares the initial values of
// two states of the same type to tell whether they are built alike (see StateShape). Comparing
// with Equals would not do: a record compares a list it holds by reference, so two states built
// alike, each with a list of its own, would count as two different states.
//
// So two values are compared deeply, and every value is the same as itself, which Equals does not
// promise:
//
// - Two delegates are the same, since what they do cannot be compared.
// - Arrays are compared by their dimensions and elements.
// - The collections of .NET are compared by their content, not by how they keep it: dictionaries
//   by looking up every key, and the others by their elements in order. Two lists with different
//   capacities are the same, and so are two dictionaries whose entries were added in another order.
//   One that is a value type, such as an ImmutableArray, is compared by its fields, which hold its
//   content.
// - The other types of .NET itself, such as numbers, strings, times, and addresses, are compared as
//   their Equals compares them, so two NaNs are the same, as are 1.0m and 1.00m. The generic ones,
//   such as tuples, are compared by their fields, since they hold values of any type.
// - Everything else, such as the records, classes, and structs of an application, is compared field
//   by field, including private fields and those of base classes.
//
// A pair of references that is compared again is taken to be the same, so that a cycle ends; if it
// is not, the comparison that is under way finds out.
//
// ExpectItemsAsync compares by content instead, as its items promise to be compared, which differs
// in what the state cache rightly tells apart, since two states of the same type that hold
// collections of different types are not built alike:
//
// - Two collections of different types are the same if both hold nothing but their elements and
//   these are the same in the same order, or if both are dictionaries of .NET with the same
//   entries. A projection and its test that build a list alike, with a collection expression for
//   an IReadOnlyList, build two lists of two types, since the compiler creates such a type in the
//   assembly that holds the expression. A collection of an application may hold more than its
//   elements, a string is no collection of characters to an item, a lazy sequence holds nothing
//   yet, and an array of more than one dimension has a shape that a list does not have, so they
//   are still told apart.
// - Two JSON values are compared by the JSON they hold, which their Equals does not compare.
//
// Comparing items as JSON instead, as ThenEvents compares events, would take items that differ in a
// field that is not written for the same, and tell items apart that differ only in how a number or
// a time is written, so the items are compared as values.
internal static class Sameness
{
    public static bool IsSame(object? left, object? right) => IsSame(left, right, new Comparison(isByContent: false));

    public static bool IsSameContent(object? left, object? right) => IsSame(left, right, new Comparison(isByContent: true));

    private static bool IsSame(object? left, object? right, Comparison comparison)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (ReferenceEquals(left, right))
        {
            return true;
        }

        // A JsonNode is of a type of its own for every way a value was made, so two nodes of the
        // same JSON may be of two types.
        if (comparison.IsByContent && left is JsonNode leftNode && right is JsonNode rightNode)
        {
            return JsonNode.DeepEquals(leftNode, rightNode);
        }

        var type = left.GetType();
        if (type != right.GetType())
        {
            return comparison.IsByContent && IsSameCollectionOfAnotherType(left, right, comparison);
        }

        if (left is Delegate)
        {
            return true;
        }

        if (comparison.IsByContent && left is JsonElement leftElement)
        {
            return IsSameJsonElement(leftElement, (JsonElement)right);
        }

        // A reference is recorded before its parts are compared, so that a part referring back to
        // it ends the comparison. A value type cannot refer back to itself, and is boxed anew for
        // every comparison, so it is not recorded.
        if (!type.IsValueType && !comparison.Visit(left, right))
        {
            return true;
        }

        if (left is Array leftArray)
        {
            return IsSameArray(leftArray, (Array)right, comparison);
        }

        // A collection of .NET that is a value type, such as an ImmutableArray, wraps an array or
        // another collection, which its fields compare, also for its default value, which cannot
        // be enumerated.
        if (!type.IsValueType && IsCollectionOfDotNet(type))
        {
            return left is IDictionary leftDictionary
                ? IsSameDictionary(leftDictionary, (IDictionary)right, comparison)
                : left is IEnumerable leftSequence && IsSameSequence(leftSequence, (IEnumerable)right, comparison);
        }

        if (type.IsPrimitive || type.IsEnum || (!type.IsGenericType && IsOfDotNet(type)))
        {
            return left.Equals(right);
        }

        return IsSameFields(type, left, right, comparison);
    }

    // An element that is not set holds no JSON, which DeepEquals throws for, so two of them are
    // the same, as two values that are not set are, and one is never the same as one that is set.
    private static bool IsSameJsonElement(JsonElement left, JsonElement right)
    {
        var isLeftSet = left.ValueKind != JsonValueKind.Undefined;
        var isRightSet = right.ValueKind != JsonValueKind.Undefined;

        if (!isLeftSet || !isRightSet)
        {
            return isLeftSet == isRightSet;
        }

        return JsonElement.DeepEquals(left, right);
    }

    private static bool IsSameCollectionOfAnotherType(object left, object right, Comparison comparison)
    {
        var isDictionaries =
            left is IDictionary && right is IDictionary && IsCollectionOfDotNet(left.GetType()) && IsCollectionOfDotNet(right.GetType());

        if (!isDictionaries && !(IsPlainCollection(left) && IsPlainCollection(right)))
        {
            return false;
        }

        if (!left.GetType().IsValueType && !right.GetType().IsValueType && !comparison.Visit(left, right))
        {
            return true;
        }

        return isDictionaries
            ? IsSameDictionary((IDictionary)left, (IDictionary)right, comparison)
            : IsSameSequence((IEnumerable)left, (IEnumerable)right, comparison);
    }

    private static bool IsSameArray(Array left, Array right, Comparison comparison)
    {
        if (left.Rank != right.Rank)
        {
            return false;
        }

        for (var dimension = 0; dimension < left.Rank; dimension++)
        {
            if (left.GetLength(dimension) != right.GetLength(dimension))
            {
                return false;
            }
        }

        return IsSameSequence(left, right, comparison);
    }

    private static bool IsSameDictionary(IDictionary left, IDictionary right, Comparison comparison)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        foreach (DictionaryEntry entry in left)
        {
            if (!right.Contains(entry.Key) || !IsSame(entry.Value, right[entry.Key], comparison))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSameSequence(IEnumerable left, IEnumerable right, Comparison comparison)
    {
        var leftEnumerator = left.GetEnumerator();
        var rightEnumerator = right.GetEnumerator();

        try
        {
            while (true)
            {
                var hasLeft = leftEnumerator.MoveNext();
                var hasRight = rightEnumerator.MoveNext();

                if (hasLeft != hasRight)
                {
                    return false;
                }

                if (!hasLeft)
                {
                    return true;
                }

                if (!IsSame(leftEnumerator.Current, rightEnumerator.Current, comparison))
                {
                    return false;
                }
            }
        }
        finally
        {
            (leftEnumerator as IDisposable)?.Dispose();
            (rightEnumerator as IDisposable)?.Dispose();
        }
    }

    private static bool IsSameFields(Type type, object left, object right, Comparison comparison)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (!IsSame(field.GetValue(left), field.GetValue(right), comparison))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // A collection that holds nothing but its elements, in order: an array of one dimension, a
    // collection of .NET that is no dictionary, or one that the compiler creates for a collection
    // expression. An ImmutableArray that is not set cannot be enumerated, so it is the same only as
    // another one that is not set, which is of the same type.
    private static bool IsPlainCollection(object value)
    {
        var type = value.GetType();

        if (value is not IEnumerable || value is IDictionary || IsUnsetImmutableArray(value))
        {
            return false;
        }

        return (type.IsArray && type.GetArrayRank() == 1) || IsCollectionOfDotNet(type) || IsCreatedForACollectionExpression(type);
    }

    private static bool IsUnsetImmutableArray(object value)
    {
        var type = value.GetType();

        return type.IsGenericType &&
            type.GetGenericTypeDefinition() == typeof(ImmutableArray<>) &&
            type.GetProperty(nameof(ImmutableArray<object>.IsDefault))?.GetValue(value) is true;
    }

    // The compiler names the types it creates for collection expressions, such as
    // <>z__ReadOnlyArray<T>, so that no code can name them, and puts them in no namespace.
    private static bool IsCreatedForACollectionExpression(Type type) =>
        type.Namespace is null &&
        type.Name.StartsWith("<>z__", StringComparison.Ordinal) &&
        type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false);

    // The collections of .NET live in System.Collections and the namespaces below it. A type of an
    // application that is a collection as well is compared by its fields, since it may hold more
    // than its elements.
    private static bool IsCollectionOfDotNet(Type type) =>
        type.Namespace is { } name && (name == "System.Collections" || name.StartsWith("System.Collections.", StringComparison.Ordinal));

    private static bool IsOfDotNet(Type type) =>
        type.Namespace is { } name && (name == "System" || name.StartsWith("System.", StringComparison.Ordinal));

    // What a comparison carries from one value to the next: whether it compares by content, and the
    // pairs of references it has compared so far.
    private sealed class Comparison(bool isByContent)
    {
        private readonly HashSet<(object, object)> _visited = new(ReferencePairComparer.Instance);

        public bool IsByContent { get; } = isByContent;

        // Records the pair, and tells whether it was compared before.
        public bool Visit(object left, object right) => _visited.Add((left, right));
    }

    // Compares pairs of references by identity, since two values that Equals takes for equal may
    // still be two different objects, each of which has to be compared.
    private sealed class ReferencePairComparer : IEqualityComparer<(object Left, object Right)>
    {
        public static readonly ReferencePairComparer Instance = new();

        public bool Equals((object Left, object Right) x, (object Left, object Right) y) =>
            ReferenceEquals(x.Left, y.Left) && ReferenceEquals(x.Right, y.Right);

        public int GetHashCode((object Left, object Right) pair) =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(pair.Left), RuntimeHelpers.GetHashCode(pair.Right));
    }
}
