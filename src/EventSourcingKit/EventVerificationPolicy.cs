namespace EventSourcingKit;

public enum EventVerificationPolicy
{
    None,
    VerifyHashOnly,
    VerifySignature // Signature verification implies hash verification
}

