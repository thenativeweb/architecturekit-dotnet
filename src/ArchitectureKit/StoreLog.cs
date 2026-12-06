using System;
using Microsoft.Extensions.Logging;

namespace ArchitectureKit;

// The messages the store logs. They are generated, so that a message that is not logged costs
// nothing to build. A projection is named by its name, or, without one, by the subject it reads,
// as the exceptions name it (see ProjectionNotCaughtUpException).
internal static partial class StoreLog
{
    // Reading again is a warning, since reading failed, although the projection goes on by itself.
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "The projection '{Projection}' of the subject '{Subject}' reads again in {Delay}, attempt {Attempt}.")]
    public static partial void ProjectionReadsAgain(ILogger logger, Exception failure, string projection, string subject, TimeSpan delay, int attempt);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "The projection of the subject '{Subject}' reads again in {Delay}, attempt {Attempt}.")]
    public static partial void UnnamedProjectionReadsAgain(ILogger logger, Exception failure, string subject, TimeSpan delay, int attempt);
}
