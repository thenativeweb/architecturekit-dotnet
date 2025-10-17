namespace Pulse.Store;

public interface IEventRegistration
{
  Task RegisterDomainEvents(CancellationToken cancellationToken);
}
