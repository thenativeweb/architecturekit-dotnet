using Pulse.Projecting;

namespace Pulse.Annotations;

/// <summary>
///   Marks projections that aggregate arbitrary event data into a single instance.
/// </summary>
public abstract record InstanceProjection<T> : Projection<T> where T : class;

