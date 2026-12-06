namespace ArchitectureKit;

/// <summary>
/// A view that records how far its projection has come. <see cref="InMemoryView{TKey, TItem}"/> is
/// one.
/// </summary>
/// <remarks>
/// It is meant for a view that keeps no transaction, since a tracked projection (see
/// <see cref="Projection.Tracking(IProjection, IRevisionSink[])"/>) records the revision once the
/// projection has applied the event, apart from its data. Where data
/// and revision have to become durable together, as in a view in a database, the revision belongs
/// inside the transaction, so the projection has to write it itself.
/// </remarks>
public interface IRevisionSink
{
    /// <summary>
    /// Records an event as processed. Events may arrive more than once, and out of order after a
    /// restart, so an older ID never moves the revision backwards.
    /// </summary>
    /// <param name="eventId">The ID of the event.</param>
    void Seen(string eventId);
}
