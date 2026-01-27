using Pulse.Annotations;

namespace Pulse.Projecting;

public interface IProjectable<T> where T : class
{
    public T Project(Event @event);
}
