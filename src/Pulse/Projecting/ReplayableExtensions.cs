using Pulse.Annotations;

namespace Pulse.Projecting;

public static class ReplayableExtensions
{
  public static ProjectionChange<T> GetInitialProjectionChange<T>(
    this IReplayable<T> replayable,
    Event evnt
  ) where T : IReplayable<T>, new()
    => new(evnt, replayable.Apply(evnt.Data));
}
