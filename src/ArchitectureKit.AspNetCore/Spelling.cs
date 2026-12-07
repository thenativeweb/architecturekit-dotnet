using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace ArchitectureKit.AspNetCore;

// Writes a value field by field, so that two values come out the same exactly when they are equal
// in every field. It is what the tag of an answer learns about the query it answers, so a field
// that is left out would let two callers share a tag, and one of them see the answer of the other.
//
// That is why it does not use JSON, which leaves out fields that are not public or that are
// ignored, nor ToString or GetHashCode, which a type defines as it likes. Instead it reads every
// field, those that are not public and those of base types too, as in every other language of the
// kit.
//
// Collections of .NET are written by what they hold, rather than by their fields, which hold more
// than that, such as the room that a list keeps for growing, and the count of its changes. A
// dictionary and a set are written ordered by how their entries are written, since the order in
// which they hand them out says nothing about what they hold.
//
// Functions and pointers cannot be written down, and neither can a value that holds itself. For
// those, it returns null, and the answer goes without a tag, rather than with one that might match
// where it should not.
internal static class Spelling
{
    private static readonly ConcurrentDictionary<Type, Shape> Shapes = new();

    public static string? Of(object? value)
    {
        var writer = new StringBuilder();
        if (value is null)
        {
            writer.Append("null");

            return writer.ToString();
        }

        writer.Append(value.GetType());

        // A collection of .NET may throw while it hands out what it holds, such as an ImmutableArray
        // that was never set, and a chain too long to follow throws before the stack runs out. Either
        // way, the value cannot be written down, so the answer goes without a tag.
        try
        {
            return Spell(writer, value, value.GetType(), new HashSet<object>(ReferenceEqualityComparer.Instance)) ? writer.ToString() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // Writes a single value, of the type that its field or its collection declares. The values on
    // the path to it are kept in onPath, so that a value that holds itself ends in false rather than
    // in an endless recursion.
    private static bool Spell(StringBuilder writer, object? value, Type declaredType, HashSet<object> onPath)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();

        if (value is null)
        {
            writer.Append("null");

            return true;
        }

        // The same value may stand for different types, such as 1 for an int and for a long in a
        // field of type object, so a type other than the declared one is written as well.
        var type = value.GetType();
        if (type != (Nullable.GetUnderlyingType(declaredType) ?? declaredType))
        {
            writer.Append(type);
        }

        switch (value)
        {
            case Delegate or IntPtr or UIntPtr or Pointer:
                return false;

            case string text:
                AppendQuoted(writer, text);

                return true;

            case char character:
                AppendQuoted(writer, character.ToString());

                return true;

            case bool boolean:
                writer.Append(boolean ? "true" : "false");

                return true;

            case Enum:
                writer.Append(((IFormattable)value).ToString("D", CultureInfo.InvariantCulture));

                return true;

            // Numbers are written as .NET writes them to be read back, so that two numbers that
            // differ come out differently.
            case IFormattable number when type.IsPrimitive || value is decimal:
                writer.Append(number.ToString(null, CultureInfo.InvariantCulture));

                return true;
        }

        var shape = Shapes.GetOrAdd(type, Shape.Of);

        return type.IsValueType
            ? SpellShaped(writer, value, shape, onPath)
            : SpellReferenced(value, onPath, () => SpellShaped(writer, value, shape, onPath));
    }

    private static bool SpellShaped(StringBuilder writer, object value, Shape shape, HashSet<object> onPath) => shape.Kind switch
    {
        ShapeKind.Sequence => SpellElements(writer, (IEnumerable)value, shape.ElementType, onPath),
        ShapeKind.Set => SpellOrderedElements(writer, (IEnumerable)value, shape.ElementType, onPath),
        ShapeKind.Dictionary => SpellEntries(writer, (IDictionary)value, shape.KeyType, shape.ElementType, onPath),
        _ => SpellFields(writer, value, shape.Fields, onPath),
    };

    // Writes what a value of a reference type holds, unless it is already on the path, which means
    // that the value holds itself. The same value twice next to each other is no such value.
    private static bool SpellReferenced(object value, HashSet<object> onPath, Func<bool> spell)
    {
        if (!onPath.Add(value))
        {
            return false;
        }

        try
        {
            return spell();
        }
        finally
        {
            onPath.Remove(value);
        }
    }

    private static bool SpellFields(StringBuilder writer, object value, FieldInfo[] fields, HashSet<object> onPath)
    {
        writer.Append('{');

        for (var index = 0; index < fields.Length; index++)
        {
            if (index > 0)
            {
                writer.Append(',');
            }

            writer.Append(fields[index].Name).Append(':');

            if (!Spell(writer, fields[index].GetValue(value), fields[index].FieldType, onPath))
            {
                return false;
            }
        }

        writer.Append('}');

        return true;
    }

    // An array with more than one dimension is written with its lengths, so that one of 2 by 3
    // items is told apart from one of 3 by 2.
    private static bool SpellElements(StringBuilder writer, IEnumerable elements, Type elementType, HashSet<object> onPath)
    {
        if (elements is Array { Rank: > 1 } array)
        {
            writer.Append(string.Join('x', Enumerable.Range(0, array.Rank).Select(dimension => array.GetLength(dimension).ToString(CultureInfo.InvariantCulture))));
        }

        writer.Append('[');

        var isFirst = true;
        foreach (var element in elements)
        {
            if (!isFirst)
            {
                writer.Append(',');
            }

            isFirst = false;

            if (!Spell(writer, element, elementType, onPath))
            {
                return false;
            }
        }

        writer.Append(']');

        return true;
    }

    private static bool SpellOrderedElements(StringBuilder writer, IEnumerable elements, Type elementType, HashSet<object> onPath)
    {
        var spelledElements = new List<string>();
        foreach (var element in elements)
        {
            var spelledElement = new StringBuilder();
            if (!Spell(spelledElement, element, elementType, onPath))
            {
                return false;
            }

            spelledElements.Add(spelledElement.ToString());
        }

        spelledElements.Sort(StringComparer.Ordinal);
        writer.Append('[').AppendJoin(',', spelledElements).Append(']');

        return true;
    }

    private static bool SpellEntries(StringBuilder writer, IDictionary entries, Type keyType, Type valueType, HashSet<object> onPath)
    {
        var spelledEntries = new List<(string Key, string Value)>();
        var enumerator = entries.GetEnumerator();
        while (enumerator.MoveNext())
        {
            var spelledKey = new StringBuilder();
            var spelledValue = new StringBuilder();
            if (!Spell(spelledKey, enumerator.Key, keyType, onPath) || !Spell(spelledValue, enumerator.Value, valueType, onPath))
            {
                return false;
            }

            spelledEntries.Add((spelledKey.ToString(), spelledValue.ToString()));
        }

        spelledEntries.Sort((left, right) => string.CompareOrdinal(left.Key, right.Key));
        writer.Append('{').AppendJoin(',', spelledEntries.Select(entry => $"{entry.Key}:{entry.Value}")).Append('}');

        return true;
    }

    // A quote and a backslash in the text are escaped, so that the end of a text cannot be told
    // apart from a quote within it.
    private static void AppendQuoted(StringBuilder writer, string text)
    {
        writer.Append('"').Append(text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)).Append('"');
    }

    private enum ShapeKind
    {
        Fields,
        Sequence,
        Set,
        Dictionary,
    }

    // How a type is written, which is looked up once per type.
    private sealed record Shape(ShapeKind Kind, Type ElementType, Type KeyType, FieldInfo[] Fields)
    {
        private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        public static Shape Of(Type type)
        {
            if (type.IsArray)
            {
                return new Shape(ShapeKind.Sequence, type.GetElementType() ?? typeof(object), typeof(object), []);
            }

            // Only the collections of .NET are written by what they hold, since a collection of the
            // application may hold more than that, which its fields hold as well.
            var isCollectionOfDotNet = type.Namespace is { } typeNamespace &&
                (typeNamespace == "System.Collections" || typeNamespace.StartsWith("System.Collections.", StringComparison.Ordinal)) &&
                typeof(IEnumerable).IsAssignableFrom(type);
            if (!isCollectionOfDotNet)
            {
                return new Shape(ShapeKind.Fields, typeof(object), typeof(object), FieldsOf(type));
            }

            var interfaces = type.GetInterfaces();
            if (typeof(IDictionary).IsAssignableFrom(type))
            {
                var dictionary = interfaces.FirstOrDefault(implemented => implemented.IsGenericType &&
                    (implemented.GetGenericTypeDefinition() == typeof(IDictionary<,>) || implemented.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)));
                var arguments = dictionary?.GetGenericArguments() ?? [typeof(object), typeof(object)];

                return new Shape(ShapeKind.Dictionary, arguments[1], arguments[0], []);
            }

            var set = interfaces.FirstOrDefault(implemented => implemented.IsGenericType &&
                (implemented.GetGenericTypeDefinition() == typeof(ISet<>) || implemented.GetGenericTypeDefinition() == typeof(IReadOnlySet<>)));
            if (set is not null)
            {
                return new Shape(ShapeKind.Set, set.GetGenericArguments()[0], typeof(object), []);
            }

            var sequence = interfaces.FirstOrDefault(implemented => implemented.IsGenericType && implemented.GetGenericTypeDefinition() == typeof(IEnumerable<>));

            return new Shape(ShapeKind.Sequence, sequence?.GetGenericArguments()[0] ?? typeof(object), typeof(object), []);
        }

        // Every field, of the type and of its base types, those of a base type first, each in the
        // order of its declaration, so that a value comes out the same every time.
        private static FieldInfo[] FieldsOf(Type type)
        {
            var types = new List<Type>();
            for (var current = type; current is not null && current != typeof(object) && current != typeof(ValueType); current = current.BaseType)
            {
                types.Insert(0, current);
            }

            return [.. types.SelectMany(declaringType => declaringType.GetFields(InstanceFields).OrderBy(field => field.MetadataToken))];
        }
    }
}
