using NSec.Cryptography;

namespace Pulse.Store;

internal class EventVerificationOptionsProvider : IEventVerificationOptionsProvider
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

        byte[] bytes;
        using (var stream = new FileStream(keyFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes, 0, bytes.Length);
        }

        var publicKey = PublicKey.Import(
            SignatureAlgorithm.Ed25519,
            bytes,
            KeyBlobFormat.PkixPublicKeyText
        );

        Key = publicKey.Export(KeyBlobFormat.PkixPublicKey);
    }
}

