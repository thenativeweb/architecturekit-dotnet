using System;
using Microsoft.Extensions.Logging;

namespace ArchitectureKit;

// The messages about the runs of projections, which the store logs, and the container for the
// projections it runs, both with the category of the store. They are generated, so that a message
// that is not logged costs nothing to build. A projection is named by its name, or, without one,
// by the subject it reads, as the exceptions name it (see ProjectionNotCaughtUpException).
//
// Operators filter and alert on the IDs and names of the events, so the names are set explicitly,
// rather than taken from the names of the methods, which would rename an event whenever its method
// is renamed. A projection without a name has events of its own, since the message of a generated
// logger has to name every value it takes.
internal static partial class StoreLog
{
    // Reading again is a warning, since reading failed, although the projection goes on by itself.
    [LoggerMessage(
        EventId = 1,
        EventName = "ProjectionReadsAgain",
        Level = LogLevel.Warning,
        Message = "The projection '{Projection}' of the subject '{Subject}' reads again in {Delay}, attempt {Attempt}.")]
    public static partial void ProjectionReadsAgain(ILogger logger, Exception failure, string projection, string subject, TimeSpan delay, int attempt);

    [LoggerMessage(
        EventId = 2,
        EventName = "UnnamedProjectionReadsAgain",
        Level = LogLevel.Warning,
        Message = "The projection of the subject '{Subject}' reads again in {Delay}, attempt {Attempt}.")]
    public static partial void UnnamedProjectionReadsAgain(ILogger logger, Exception failure, string subject, TimeSpan delay, int attempt);

    // A projection that the container runs and that has failed for good stops the application,
    // which is critical, as it is for the host when a BackgroundService stops it.
    [LoggerMessage(
        EventId = 3,
        EventName = "ProjectionStopsTheApplication",
        Level = LogLevel.Critical,
        Message = "The projection '{Projection}' of the subject '{Subject}' failed, so the application stops.")]
    public static partial void ProjectionStopsTheApplication(ILogger logger, Exception failure, string projection, string subject);

    [LoggerMessage(
        EventId = 4,
        EventName = "UnnamedProjectionStopsTheApplication",
        Level = LogLevel.Critical,
        Message = "The projection of the subject '{Subject}' failed, so the application stops.")]
    public static partial void UnnamedProjectionStopsTheApplication(ILogger logger, Exception failure, string subject);
}
