using Pulse.Annotations;

namespace Pulse.Replaying;

public interface IReplayService<T> where T : IReplayable<T>, new()
{
  Task<AuditTrail<T>> GetAuditTrail(
    Subject subject,
    CancellationToken cancellationToken
  );  
  Task<T> GetCurrentState(
    Subject subject,
    CancellationToken cancellationToken
  );
}
