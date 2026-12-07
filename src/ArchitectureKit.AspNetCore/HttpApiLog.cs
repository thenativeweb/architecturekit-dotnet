using System;
using Microsoft.Extensions.Logging;

namespace ArchitectureKit.AspNetCore;

// The messages that the kit logs about the requests it answers, with the category of HttpApi. Their
// event IDs start at 100, apart from those of the core package. They are generated, so that a
// message that is not logged costs nothing to build. The route is the pattern of the endpoint,
// rather than the path, so that the entries of one route belong together and name no IDs.
internal static partial class HttpApiLog
{
    [LoggerMessage(
        EventId = 100,
        Level = LogLevel.Error,
        Message = "The request {Method} '{Route}' failed and was answered with the status {Status}.")]
    public static partial void Failed(ILogger logger, Exception failure, string method, string route, int status);

    // A refusal is no failure of the server, so it is information, logged for the details that
    // the caller is not told.
    [LoggerMessage(
        EventId = 101,
        Level = LogLevel.Information,
        Message = "The request {Method} '{Route}' was refused with the status {Status}.")]
    public static partial void Refused(ILogger logger, Exception refusal, string method, string route, int status);
}
