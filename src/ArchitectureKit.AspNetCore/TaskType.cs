using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace ArchitectureKit.AspNetCore;

// Tells whether a type is a task, which an answer must not be: it would be encoded rather than
// its result, which sends the internals of a task that is done to the caller, and blocks the
// request for one that is still running. A task gets there when a function returns one without
// awaiting it, which the compiler does not warn about by default, since CS1998 is gone with the
// SDK of .NET 10, and IDE0390, which follows it, is off. A task is refused rather than awaited,
// which would hide the mistake, and would not cancel with the request.
//
// A task that is configured, as CA2007 asks for, and the one of Task.Yield are tasks as well,
// written another way, which would be encoded as an empty object, and so is an asynchronous
// sequence that is configured, for the fields of the answer to a command. The result of a query
// refuses every asynchronous sequence before, with a text of its own (see AsynchronousSequenceType).
// They are listed one by one, rather than refusing every type with a method GetAwaiter, so that a
// type of the application that happens to have one is still encoded.
internal static class TaskType
{
    private static readonly Type[] _types =
    [
        typeof(ValueTask),
        typeof(ConfiguredTaskAwaitable),
        typeof(ConfiguredValueTaskAwaitable),
        typeof(YieldAwaitable),
    ];

    private static readonly Type[] _genericTypes =
    [
        typeof(ValueTask<>),
        typeof(ConfiguredTaskAwaitable<>),
        typeof(ConfiguredValueTaskAwaitable<>),
        typeof(ConfiguredCancelableAsyncEnumerable<>),
    ];

    public static bool Is(Type type) =>
        typeof(Task).IsAssignableFrom(type) ||
        _types.Contains(type) ||
        (type.IsGenericType && _genericTypes.Contains(type.GetGenericTypeDefinition()));
}
