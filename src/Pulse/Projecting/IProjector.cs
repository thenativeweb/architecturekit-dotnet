namespace Pulse.Projecting;

internal interface IProjector
{
    public Task Project<TEvent>(
        Event<TEvent> @event,
        CancellationToken cancellationToken
    ) where TEvent : class, IEventData;
}
