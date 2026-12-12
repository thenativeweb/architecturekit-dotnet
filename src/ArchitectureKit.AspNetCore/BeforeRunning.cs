using System;
using System.Runtime.CompilerServices;

namespace ArchitectureKit.AspNetCore;

// Marks an unknown outcome, or a view that did not catch up, that came before a command or a query
// ran, from the function for the user or from turning the request into a command or a query. Then
// the request has no outcome yet, and its answer must not say that it may have succeeded, or that
// it has. The mark is kept next to the exception, rather than in an exception around it, so that
// its type and its text stay as they are, a catch of the application still matches it, and it
// survives being wrapped by the application. It is kept in a table of its own, as the command is
// (see Handled), so that the kit adds nothing to the data of the exception, which error reporters
// and loggers write out.
internal static class BeforeRunning
{
    private static readonly ConditionalWeakTable<Exception, object> _marked = new();

    public static Exception Mark(Exception exception)
    {
        if (StatusTable.Find(exception, candidate => candidate is OutcomeUnknownException or NotCaughtUpException) is not null)
        {
            _marked.AddOrUpdate(exception, true);
        }

        return exception;
    }

    public static bool IsMarked(Exception exception)
    {
        return StatusTable.Find(exception, candidate => _marked.TryGetValue(candidate, out _)) is not null;
    }
}
