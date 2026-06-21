namespace EventSourcingKit;

public interface IReplayable<T>
{
    public T Apply(Event @event);
}
