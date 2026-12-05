using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;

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
internal static class Sameness
{
    public static bool IsSame(object? left, object? right) => IsSame(left, right, new HashSet<(object, object)>(ReferencePairComparer.Instance));

    private static bool IsSame(object? left, object? right, HashSet<(object, object)> visited)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (ReferenceEquals(left, right))
        {
            return true;
        }

        var type = left.GetType();
        if (type != right.GetType())
        {
            return false;
        }

        if (left is Delegate)
        {
            return true;
        }

        // A reference is recorded before its parts are compared, so that a part referring back to
        // it ends the comparison. A value type cannot refer back to itself, and is boxed anew for
        // every comparison, so it is not recorded.
        if (!type.IsValueType && !visited.Add((left, right)))
        {
            return true;
        }

        if (left is Array leftArray)
        {
            return IsSameArray(leftArray, (Array)right, visited);
        }

        // A collection of .NET that is a value type, such as an ImmutableArray, wraps an array or
        // another collection, which its fields compare, also for its default value, which cannot
        // be enumerated.
        if (!type.IsValueType && IsCollectionOfDotNet(type))
        {
            return left is IDictionary leftDictionary
                ? IsSameDictionary(leftDictionary, (IDictionary)right, visited)
                : left is IEnumerable leftSequence && IsSameSequence(leftSequence, (IEnumerable)right, visited);
        }

        if (type.IsPrimitive || type.IsEnum || (!type.IsGenericType && IsOfDotNet(type)))
        {
            return left.Equals(right);
        }

        return IsSameFields(type, left, right, visited);
    }

    private static bool IsSameArray(Array left, Array right, HashSet<(object, object)> visited)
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

        return IsSameSequence(left, right, visited);
    }

    private static bool IsSameDictionary(IDictionary left, IDictionary right, HashSet<(object, object)> visited)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        foreach (DictionaryEntry entry in left)
        {
            if (!right.Contains(entry.Key) || !IsSame(entry.Value, right[entry.Key], visited))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSameSequence(IEnumerable left, IEnumerable right, HashSet<(object, object)> visited)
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

                if (!IsSame(leftEnumerator.Current, rightEnumerator.Current, visited))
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

    private static bool IsSameFields(Type type, object left, object right, HashSet<(object, object)> visited)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (!IsSame(field.GetValue(left), field.GetValue(right), visited))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // The collections of .NET live in System.Collections and the namespaces below it. A type of an
    // application that is a collection as well is compared by its fields, since it may hold more
    // than its elements.
    private static bool IsCollectionOfDotNet(Type type) =>
        type.Namespace is { } name && (name == "System.Collections" || name.StartsWith("System.Collections.", StringComparison.Ordinal));

    private static bool IsOfDotNet(Type type) =>
        type.Namespace is { } name && (name == "System" || name.StartsWith("System.", StringComparison.Ordinal));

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
