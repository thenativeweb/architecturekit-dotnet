using Pulse.Annotations;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Projecting;

/// <summary>
///   Marks projections that generate many uniquely identified instances.
/// </summary>
public interface ICollectionProjection<T, TId> : IId<TId>, IReplayable<T>
{
    /// <summary>
    ///   This is used by the projector to determine which instance to load and update.
    /// </summary>
    public static abstract TId GetId(Event @event);
}

/// <summary>
///   Marks projections that aggregate arbitrary event data into a single instance.
/// </summary>
public interface IInstanceProjection<T> : IReplayable<T>;
