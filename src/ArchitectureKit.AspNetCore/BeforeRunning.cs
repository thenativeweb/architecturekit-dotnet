using System;

namespace ArchitectureKit.AspNetCore;

// Marks an unknown outcome, or a view that did not catch up, that came before a command or a query
// ran, from the function for the user or from turning the request into a command or a query. Then
// the request has no outcome yet, and its answer must not say that it may have succeeded, or that
// it has. The mark lives in the data of the exception, rather than in an exception around it, so
// that its type and its text stay as they are, a catch of the application still matches it, and
// it survives being wrapped by the application.
internal static class BeforeRunning
{
    private const string Key = "ArchitectureKit.AspNetCore.BeforeRunning";

    public static Exception Mark(Exception exception)
    {
        if (StatusTable.Find(exception, candidate => candidate is OutcomeUnknownException or NotCaughtUpException) is not null)
        {
            exception.Data[Key] = true;
        }

        return exception;
    }

    public static bool IsMarked(Exception exception)
    {
        return StatusTable.Find(exception, candidate => candidate.Data.Contains(Key)) is not null;
    }
}
