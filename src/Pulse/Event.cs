using Pulse.Annotations;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse;

public record Event : EventMetadata
{
    public required IEventData Data { get; init; }
}

public record EventMetadata
{
    public required uint Id { get; init; }
    public required DateTimeOffset Time { get; init; }
    public required string Source { get; init; }
    public required string Type { get; init; }
    public required Subject Subject { get; init; }
    public required EventIntegrity Integrity { get; init; }
}

public record EventIntegrity
{
    public required string? Signature { get; init; }
    public required string? Hash { get; init; }
    public bool SignatureVerified { get; init; }
    public bool HashVerified { get; init; }
}

public record EventCandidate(
    Subject Subject,
    IEventData Data
);
