using System;

namespace ArchitectureKit;

// The kit reads and writes the data of events by reflection, which neither Native AOT nor a trimmed
// application supports. Under Native AOT, it would write the data of every event as {}, and derive
// empty schemas. A trimmed application, which still runs on the JIT, turns off reflection for
// System.Text.Json, but the kit brings a resolver of its own, which goes on reading by reflection,
// so it would write only what the trimmer left of the data of events, such as the properties that
// the application reads itself, and derive schemas that describe just that. So the kit refuses to
// run in either, where the application starts, rather than lose data silently.
//
// Native AOT is told by the lack of dynamic code, and trimming by reflection being turned off for
// System.Text.Json, which the SDK turns off for a project that sets PublishTrimmed, as soon as it is
// built, so that this shows with dotnet run already. Native AOT turns off reflection as well, so it
// is checked first, so that an application there is told about what it has to change.
//
// Both are handed in rather than read here, so that the tests, which run neither under Native AOT
// nor trimmed, can check the refusals.
internal static class UnsupportedRuntime
{
    public static void ThrowIfUnsupported(bool isDynamicCodeSupported, bool isReflectionEnabledByDefault)
    {
        if (!isDynamicCodeSupported)
        {
            throw new NotSupportedException("ArchitectureKit does not support Native AOT, since it reads and writes the data of events by reflection; publish the application without PublishAot instead.");
        }

        if (!isReflectionEnabledByDefault)
        {
            throw new NotSupportedException("ArchitectureKit does not support trimming, since it reads and writes the data of events by reflection, which is turned off for System.Text.Json here; publish the application without PublishTrimmed, and leave JsonSerializerIsReflectionEnabledByDefault on.");
        }
    }
}
