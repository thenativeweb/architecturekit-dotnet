using System;

namespace ArchitectureKit;

// The kit reads and writes the data of events by reflection, which Native AOT does not support:
// there, it would write the data of every event as {}, and derive empty schemas, which it would
// register for good. So it refuses to run there, where the application starts, rather than lose
// data silently. Native AOT is told by the lack of dynamic code, not by reflection being turned off
// for System.Text.Json, since a trimmed application turns that off as well, while it still runs on
// the JIT, and fails loudly wherever the kit cannot serialize, rather than silently.
//
// Whether dynamic code is supported is handed in rather than read here, so that the tests, which
// never run under Native AOT, can check the refusal.
internal static class NativeAot
{
    public static void ThrowIfUnsupported(bool isDynamicCodeSupported)
    {
        if (!isDynamicCodeSupported)
        {
            throw new NotSupportedException("ArchitectureKit does not support Native AOT, since it reads and writes the data of events by reflection; publish the application without PublishAot instead.");
        }
    }
}
