using Pulse.Annotations;

namespace Pulse;

public interface IReplayable<T>
{
    public T Apply(IEventData @event);
}

