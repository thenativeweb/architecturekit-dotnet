using Pulse.Annotations;

namespace Pulse.Replaying;

public static class ReplayableExtensions
{
  public static StateChange<T> GetInitialChange<T>(
    this IReplayable<T> replayable,
    Event evnt
  ) where T : IReplayable<T>, new()
    => new(evnt, replayable.Apply(evnt.Data));
}
