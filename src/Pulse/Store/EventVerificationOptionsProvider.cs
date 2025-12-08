using NSec.Cryptography;

namespace Pulse.Store;

public class EventVerificationOptionsProvider : IEventVerificationOptionsProvider
{
    public byte[]? Key { get; }
    public EventVerificationPolicy Policy { get; }

    public EventVerificationOptionsProvider(
        EventVerificationPolicy policy,
        string? keyFilePath
    )
    {
        Policy = policy;

        if (policy is not EventVerificationPolicy.VerifySignature)
        {
            return;
        }

        if (!File.Exists(keyFilePath))
        {
            throw new FileNotFoundException("Public key file not found.", keyFilePath);
        }

        var publicKey = PublicKey.Import(
            SignatureAlgorithm.Ed25519,
            File.ReadAllBytes(keyFilePath),
            KeyBlobFormat.PkixPublicKeyText
        );

        Key = publicKey.Export(KeyBlobFormat.PkixPublicKey);
    }
}

