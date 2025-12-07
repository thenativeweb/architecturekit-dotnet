namespace Pulse.Projecting;

public interface IProjector
{
    public Task Project(Event @event, CancellationToken cancellationToken);
}

