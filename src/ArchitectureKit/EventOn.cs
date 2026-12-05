namespace ArchitectureKit;

/// <summary>
/// An event together with the subject it is written to, for <see cref="Store.WriteAsync"/>.
/// </summary>
/// <param name="Subject">The subject to write the event to.</param>
/// <param name="Event">The event.</param>
public sealed record EventOn(string Subject, IEvent Event);
