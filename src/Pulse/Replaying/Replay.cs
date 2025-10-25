using Pulse.Annotations;

namespace Pulse.Replaying;

internal class Replay<T> where T : IReplayable<T>, new()
{
  private readonly IList<StateChange<T>> _auditTrail = [];

  private Replay() { }

  public static Replay<T> New() => new();

  public static Replay<T> FromSnapshot(T snapshot)
  {
    // ToDo: Implement logic to create an AuditTrail from a snapshot
    throw new NotImplementedException();
  }

  public async Task<Replay<T>> ApplyEventStream(IAsyncEnumerable<Event> events)
  {
    await foreach (var evnt in events)
    {
      var newState = _auditTrail.LastOrDefault() is StateChange<T> lastChange
        ? lastChange.Apply(evnt)
        : new T().GetInitialChange(evnt);

      _auditTrail.Add(newState);
    }

    return this;
  }

  public AuditTrail<T> GetAuditTrail() => new(_auditTrail);
}
