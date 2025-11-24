namespace Pulse;

public enum EventVerificationPolicy
{
        None,
        VerifyHashOnly,
        VerifySignature // Signature verification implies hash verification
}
