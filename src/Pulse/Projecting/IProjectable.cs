using Pulse.Annotations;

namespace Pulse.Projecting;

public interface IProjectable<T>
{
    public T Project(Event @event);
}
