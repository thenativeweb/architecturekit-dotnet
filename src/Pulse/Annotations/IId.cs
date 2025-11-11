namespace Pulse.Annotations;

/// <summary>
///   Marker interface for collection projections
/// </summary>
public interface IId<T>
{
  public T Id { get; }
}
