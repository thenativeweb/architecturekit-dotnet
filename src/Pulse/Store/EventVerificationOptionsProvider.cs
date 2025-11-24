using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NSec.Cryptography;

namespace Pulse.Store;

public class EventVerificationOptionsProvider : IEventVerificationOptionsProvider
{
    // IDE0032 is a false positive: _key cannot be an auto-property because
    // the getter throws an exception when null.
#pragma warning disable IDE0032
    private readonly byte[]? _key;
#pragma warning restore IDE0032
    public byte[] Key => _key ?? throw new InvalidOperationException("Public key not configured.");
    public EventVerificationPolicy Policy { get; }

    public EventVerificationOptionsProvider(
        EventVerificationPolicy policy,
        string? keyFilePath
    )
    {
        Policy = policy;

        if (!File.Exists(keyFilePath))
        {
            throw new FileNotFoundException("Public key file not found.", keyFilePath);
        }

        var publicKey = PublicKey.Import(
            SignatureAlgorithm.Ed25519,
            File.ReadAllBytes(keyFilePath),
            KeyBlobFormat.PkixPublicKeyText
        );

        _key = publicKey.Export(KeyBlobFormat.PkixPublicKey);
    }
}
