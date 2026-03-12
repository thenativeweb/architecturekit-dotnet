namespace Pulse;

public sealed record Event<T> : EventMetadata where T : class, IEventData
{
    public required T Data { get; init; }

    public Event(Event @event)
    {
        Data = @event.Data as T ?? throw new InvalidCastException($"Cannot cast to type {typeof(T).FullName}");
        Id = @event.Id;
        Time = @event.Time;
        Source = @event.Source;
        Type = @event.Type;
        Subject = @event.Subject;
        Signature = @event.Signature;
        Hash = @event.Hash;
        SignatureVerified = @event.SignatureVerified;
        HashVerified = @event.HashVerified;
    }

    public Event ToEvent()
        => new()
        {
            Data = Data,
            Id = Id,
            Time = Time,
            Source = Source,
            Type = Type,
            Subject = Subject,
            Signature = Signature,
            Hash = Hash,
            SignatureVerified = SignatureVerified,
            HashVerified = HashVerified
        };
}

public sealed record Event : EventMetadata
{
    public required IEventData Data { get; init; }

    public dynamic ToGenericEvent()
    {
        var eventType = Data.GetType();
        var genericEventType = typeof(Event<>).MakeGenericType(eventType);

        var genericEvent = Activator.CreateInstance(genericEventType, this);
        if (genericEvent is null)
        {
            throw new InvalidOperationException($"Could not create generic event of type {genericEventType.FullName}");
        }

        return genericEvent;
    }
}

public record EventMetadata
{
    public required uint Id { get; init; }
    public required DateTimeOffset Time { get; init; }
    public required string Source { get; init; }
    public required string Type { get; init; }
    public required Subject Subject { get; init; }
    public required string? Signature { get; init; }
    public required string? Hash { get; init; }
    public bool SignatureVerified { get; init; }
    public bool HashVerified { get; init; }
}

public sealed record EventCandidate(
    Subject Subject,
    IEventData Data
);
