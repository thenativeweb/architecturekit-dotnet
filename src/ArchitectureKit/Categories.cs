using System;

namespace ArchitectureKit;

// Decides the category of a failure, which tells whether trying again may help, as the run of a
// projection decides it and as the HTTP package decides the status of an answer. Both search the
// failure and what it holds, but neither looks into a permanent failure that the kit made around
// a failure of code that is not its own, such as an upcaster or the constructor of an event, since
// the kit has decided what that failure means (see PermanentException.HasForeignCause). Otherwise
// an upcaster that throws a TransientException would make a run try again forever, while reading
// the same event fails permanently, and an answer about it is a 500.
internal static class Categories
{
    // Tells whether the search for a category ends at the exception, whatever it holds.
    public static bool IsDecided(Exception exception) => exception is PermanentException { HasForeignCause: true };

    // Finds a failure of the category in the failure or in its inner exceptions, up to a failure
    // whose category is decided. The run follows only the inner exceptions, which for an aggregate
    // is its first one, rather than every member of an aggregate, as an answer does, so that a
    // member that may pass makes the run try again only if it comes first, rather than wherever it
    // is.
    public static TCategory? Find<TCategory>(Exception failure) where TCategory : Exception
    {
        for (Exception? current = failure; current is not null; current = current.InnerException)
        {
            if (current is TCategory found)
            {
                return found;
            }

            if (IsDecided(current))
            {
                return null;
            }
        }

        return null;
    }
}
