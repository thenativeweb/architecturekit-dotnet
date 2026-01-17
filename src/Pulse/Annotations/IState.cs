namespace Pulse.Annotations;

/// <summary>
///   Marks state that is rebuilt from the event store by replaying events.
/// </summary>
public interface IState<T> : IReplayable<T> where T : class;
