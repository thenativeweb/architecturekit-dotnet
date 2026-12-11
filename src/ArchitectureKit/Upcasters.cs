using System;
using System.Collections.Generic;

namespace ArchitectureKit;

/// <summary>
/// The set of upcasters for the event types of an application, which translate stored events of an
/// older type into a newer shape, before any state or projection sees them.
/// </summary>
/// <remarks>
/// Upcasting belongs to the event types, not to whoever reads them, so the set is created once and
/// shared: every state and every projection that reads these events refers to it. That way the
/// write side and the read side always see the same events. Register all upcasters before the
/// first event is read.
/// </remarks>
public sealed class Upcasters
{
    // Bounds a chain, so that an upcaster which keeps its event type fails loudly instead of
    // running forever.
    private const int MaximumSteps = 16;

    private readonly Dictionary<string, Func<UpcastEvent, IReadOnlyList<UpcastEvent>>> _byType = [];

    /// <summary>
    /// Translates stored events of the given type into a newer shape, before any state or
    /// projection sees them. The result is never written back.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An upcaster may return several events for one, or none to leave it out.
    /// </para>
    /// <para>
    /// Upcasters are chained: if the result carries a type that has an upcaster of its own, that
    /// one runs too, so only one step per version is needed instead of one per pair of versions.
    /// A chain ends after 16 steps: an event that still has an upcaster then makes reading fail
    /// with a <see cref="PermanentException"/>, which catches an upcaster that keeps its event type
    /// and would otherwise run forever. So does an exception that an upcaster throws.
    /// </para>
    /// <para>
    /// Registering the same event type twice is a programming error, which would otherwise replace
    /// an upcaster without notice.
    /// </para>
    /// </remarks>
    /// <param name="from">The event type to translate.</param>
    /// <param name="upcast">The upcaster, which returns the events of the newer shape.</param>
    /// <returns>The set itself, so that upcasters can be registered in a chain.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="from"/> or <paramref name="upcast"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="from"/> already has an upcaster.</exception>
    public Upcasters Upcast(string from, Func<UpcastEvent, IReadOnlyList<UpcastEvent>> upcast)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(upcast);

        if (!_byType.TryAdd(from, upcast))
        {
            throw new ArgumentException($"The event type {Quoted.Of(from)} already has an upcaster.", nameof(from));
        }

        return this;
    }

    // The event types that have an upcaster, for the state cache, which tells states apart by them
    // (see StateShape).
    internal IEnumerable<string> EventTypes => _byType.Keys;

    // Runs the chain for one stored event and returns what the states or projections should see.
    // An event without an upcaster passes through untouched.
    internal IReadOnlyList<UpcastEvent> Apply(UpcastEvent @event)
    {
        var result = new List<UpcastEvent>();
        Apply(@event, MaximumSteps, result);

        return result;
    }

    private void Apply(UpcastEvent @event, int remainingSteps, List<UpcastEvent> result)
    {
        if (!_byType.TryGetValue(@event.Type, out var upcast))
        {
            result.Add(@event);
            return;
        }

        if (remainingSteps == 0)
        {
            throw new PermanentException(
                $"Upcasting the event type {Quoted.Of(@event.Type)} exceeded {MaximumSteps} steps; check for an upcaster that keeps its event type.");
        }

        IReadOnlyList<UpcastEvent> produced;
        try
        {
            produced = upcast(@event);
        }
        catch (Exception exception)
        {
            throw new PermanentException($"Upcasting the event type {Quoted.Of(@event.Type)} failed.", exception) { HasForeignCause = true };
        }

        // An upcaster may return null although its type says otherwise.
        if (produced is null)
        {
            throw new PermanentException($"The upcaster for the event type {Quoted.Of(@event.Type)} returned null.");
        }

        foreach (var next in produced)
        {
            if (next is null)
            {
                throw new PermanentException($"The upcaster for the event type {Quoted.Of(@event.Type)} returned an event that is null.");
            }

            Apply(next, remainingSteps - 1, result);
        }
    }
}
