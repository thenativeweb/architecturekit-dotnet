using Pulse.Annotations;

namespace Pulse.Utils;

public class EventDataBuilder
{
    private IEventData? _eventData;
    private uint _id;
    private Subject _subject = new("/test");

    public EventDataBuilder WithData(IEventData data)
    {
        _eventData = data;

        return this;
    }

    public EventDataBuilder WithId(uint id)
    {
        _id = id;

        return this;
    }

    public EventDataBuilder WithSubject(Subject subject)
    {
        _subject = subject;

        return this;
    }

    public Event Build()
    {
        if (_eventData is null)
        {
            throw new InvalidOperationException("Event data must be provided before building an event.");
        }

        return new Event
        {
            Data = _eventData,
            Id = _id,
            Time = DateTimeOffset.Now,
            Source = "de.pulse.tests",
            Type = EventTypeHelper.GetTypeFor(_eventData.GetType()),
            Subject = _subject,
            Signature = null,
            Hash = null
        };
    }
}

