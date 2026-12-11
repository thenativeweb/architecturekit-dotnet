using System;
using System.Threading.Tasks;

namespace ArchitectureKit.AspNetCore;

// Tells whether a type is a task, which an answer must not be: it would be encoded rather than
// its result, which sends the internals of a task that is done to the caller, and blocks the
// request for one that is still running. A task gets there when a function returns one without
// awaiting it, which the compiler does not warn about by default, since CS1998 is gone with the
// SDK of .NET 10, and IDE0390, which follows it, is off. A task is refused rather than awaited,
// which would hide the mistake, and would not cancel with the request.
internal static class TaskType
{
    public static bool Is(Type type) =>
        typeof(Task).IsAssignableFrom(type) ||
        type == typeof(ValueTask) ||
        (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ValueTask<>));
}
