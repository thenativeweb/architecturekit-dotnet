namespace Pulse.Store;

public interface IEventVerificationOptionsProvider
{
    public byte[] Key { get; }
    public EventVerificationPolicy Policy { get; }
}

