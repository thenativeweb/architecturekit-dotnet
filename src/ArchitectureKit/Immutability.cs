using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using System.Reflection;

namespace ArchitectureKit;

// Tells whether a state shares data with its copies that either of them could change, so that
// writing through one would change the other. The type rule decides whether a state may be cached
// and stepped without a Clone function, and the value rule whether the initial value may be the
// start of every read without one.
//
// A value of an immutable type cannot be changed, so sharing it is harmless:
//
// - values, strings, and enums,
// - structs whose fields are of immutable types, since a struct is copied as a whole,
// - classes and records whose fields are all readonly and of immutable types, which is what
//   positional parameters and init accessors of records yield, while set accessors and the
//   parameters of a primary constructor of a class yield fields that can be changed,
// - the immutable and frozen collections of .NET with elements of immutable types.
//
// Anything else may hold data that can be changed: arrays, the other collections, interfaces,
// abstract classes, object, and delegates, which may hold any of them.
internal static class Immutability
{
    // These types cannot be changed, although their fields say otherwise, since they hold caches,
    // or arrays that they never change.
    private static readonly FrozenSet<Type> _immutableTypes = new[] { typeof(string), typeof(BigInteger), typeof(Uri) }.ToFrozenSet();

    private static readonly FrozenSet<Type> _immutableCollections = new[]
    {
        typeof(ImmutableArray<>), typeof(ImmutableList<>), typeof(ImmutableDictionary<,>), typeof(ImmutableHashSet<>),
        typeof(ImmutableSortedDictionary<,>), typeof(ImmutableSortedSet<>), typeof(ImmutableQueue<>), typeof(ImmutableStack<>),
        typeof(FrozenDictionary<,>), typeof(FrozenSet<>),
    }.ToFrozenSet();

    private static readonly ConcurrentDictionary<Type, bool> _isImmutable = new();

    public static bool IsImmutable(Type type) => _isImmutable.GetOrAdd(type, static type => IsImmutable(type, []));

    // Tells whether a value shares data with its copies that either of them could change, at any
    // depth. Unlike the type rule, it looks at the value, so that a value whose collections are
    // all null shares nothing, and neither does an empty array, which has no element to change. A
    // delegate shares nothing either, since it holds code rather than data of the state.
    public static bool SharesData(object? value) => SharesData(value, new HashSet<object>(ReferenceEqualityComparer.Instance));

    private static bool IsImmutable(Type type, HashSet<Type> inProgress)
    {
        // A type that refers to itself, directly or through others, is immutable if the rest of it
        // is, so it is taken for immutable while it is being looked at.
        if (!inProgress.Add(type))
        {
            return true;
        }

        var isImmutable = IsImmutableCore(type, inProgress);
        inProgress.Remove(type);

        return isImmutable;
    }

    private static bool IsImmutableCore(Type type, HashSet<Type> inProgress)
    {
        if (type.IsPrimitive || type.IsEnum || type == typeof(decimal) || _immutableTypes.Contains(type))
        {
            return true;
        }

        if (ImmutableCollectionOf(type) is { } collection)
        {
            return collection.GetGenericArguments().All(argument => IsImmutable(argument, inProgress));
        }

        if (type.IsArray || type.IsPointer || type.IsFunctionPointer || type.IsInterface || type.IsAbstract
            || type == typeof(object) || typeof(Delegate).IsAssignableFrom(type))
        {
            return false;
        }

        // A struct is copied as a whole, so its own fields need not be readonly.
        return InstanceFields(type).All(field => (type.IsValueType || field.IsInitOnly) && IsImmutable(field.FieldType, inProgress));
    }

    private static bool SharesData(object? value, HashSet<object> visited)
    {
        if (value is null || value is Delegate)
        {
            return false;
        }

        var type = value.GetType();
        if (IsImmutable(type))
        {
            return false;
        }

        if (value is Array array)
        {
            return array.Length > 0;
        }

        if (!type.IsValueType)
        {
            // An object that is reached again has been looked at already.
            if (!visited.Add(value))
            {
                return false;
            }

            // An object with a field that is not readonly can be changed through every copy of a
            // reference to it.
            if (InstanceFields(type).Any(field => !field.IsInitOnly))
            {
                return true;
            }
        }

        return InstanceFields(type).Any(field => SharesData(field.GetValue(value), visited));
    }

    // Returns the immutable or frozen collection the type is, or derives from, as the frozen
    // collections of .NET are abstract, and created as types derived from them.
    private static Type? ImmutableCollectionOf(Type type)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && _immutableCollections.Contains(current.GetGenericTypeDefinition()))
            {
                return current;
            }
        }

        return null;
    }

    // Returns the fields of the type and of all types it derives from, since the fields of a base
    // class belong to every value as well.
    private static IEnumerable<FieldInfo> InstanceFields(Type type)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            foreach (var field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                yield return field;
            }
        }
    }
}
