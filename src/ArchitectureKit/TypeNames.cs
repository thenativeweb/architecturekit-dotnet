using System;
using System.Linq;

namespace ArchitectureKit;

// Names types in messages as they are written in C#, such as
// 'System.Collections.Generic.List<System.String>', rather than as the runtime names them, such as
// 'System.Collections.Generic.List`1[[System.String, ...]]'. The full name is used, so that types
// with the same name in different namespaces can be told apart.
internal static class TypeNames
{
    public static string Of(Type type)
    {
        if (type.IsGenericParameter)
        {
            return type.Name;
        }

        if (type.GetElementType() is { } elementType && type.IsArray)
        {
            return $"{Of(elementType)}[{new string(',', type.GetArrayRank() - 1)}]";
        }

        var name = WithoutArity(type.Name);
        var prefix = type.IsNested && type.DeclaringType is { } declaringType
            ? WithoutArguments(declaringType)
            : type.Namespace;
        var qualifiedName = string.IsNullOrEmpty(prefix) ? name : $"{prefix}.{name}";

        // The arguments of a nested type include those of the types it is nested in, so they are
        // all written at the end, which is unambiguous enough for a message.
        if (!type.IsGenericType)
        {
            return qualifiedName;
        }

        return $"{qualifiedName}<{string.Join(", ", type.GetGenericArguments().Select(Of))}>";
    }

    private static string WithoutArguments(Type type)
    {
        var name = WithoutArity(type.Name);
        var prefix = type.IsNested && type.DeclaringType is { } declaringType
            ? WithoutArguments(declaringType)
            : type.Namespace;

        return string.IsNullOrEmpty(prefix) ? name : $"{prefix}.{name}";
    }

    private static string WithoutArity(string name)
    {
        var arityIndex = name.IndexOf('`', StringComparison.Ordinal);

        return arityIndex < 0 ? name : name[..arityIndex];
    }
}
