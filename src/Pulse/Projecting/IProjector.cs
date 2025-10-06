namespace Pulse.Projecting;

public interface IProjector
{
  Task Project(Event evnt, CancellationToken cancellationToken);
}
