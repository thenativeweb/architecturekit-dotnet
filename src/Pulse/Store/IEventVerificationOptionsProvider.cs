namespace Pulse.Store;

public interface IEventVerificationOptionsProvider
{
    public byte[]? Key { get; } // Not null only if Policy is VerifySignature
    public EventVerificationPolicy Policy { get; }
}
