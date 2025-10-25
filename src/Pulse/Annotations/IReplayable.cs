namespace Pulse.Annotations;

/// <summary>
///   Enables implementing types to be used as models or projections
/// </summary>
public interface IReplayable<T>
{
  T Apply(IEventData evnt);
}
