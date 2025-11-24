using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse;

public record EventType(
    string Type,
    Type? EventDataType, // Null if unknown, e.g. from another app/microservice using the same event store
    bool IsPhantom,
    JsonElement? Schema
);
