using System;

namespace ArchitectureKit.AspNetCore;

// The longest time that a query waits for the revision that the caller names.
internal static class Waits
{
    // No wait at all is allowed, and answers with the view as it is. A longer wait than .NET keeps
    // is refused at once, rather than on every request.
    public static TimeSpan Checked(TimeSpan? wait)
    {
        var checkedWait = wait ?? HttpApi.DefaultWait;
        ArgumentOutOfRangeException.ThrowIfLessThan(checkedWait, TimeSpan.Zero, nameof(wait));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(checkedWait, Waiting.Longest, nameof(wait));

        return checkedWait;
    }
}
