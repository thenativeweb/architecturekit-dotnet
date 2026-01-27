namespace Pulse;

public interface IReplayable<T>
{
    public T Apply(Event @event);
}
