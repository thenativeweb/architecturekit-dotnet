namespace Pulse;

public interface IReplayable<T>
{
  T Apply(IEventData evnt);
}
