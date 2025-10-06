namespace Pulse.Store;

public interface IEventVerificationOptionsProvider
{
  byte[] Key { get; }
  EventVerificationPolicy Policy { get; }
}
