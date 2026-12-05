namespace ArchitectureKit;

/// <summary>
/// The options of a <see cref="Store"/>. The store takes them as they are when it is created, so
/// changing them afterwards changes nothing about a store in use.
/// </summary>
public class StoreOptions
{
    /// <summary>
    /// Gets or sets whether the store checks the hash of every event it reads, before any
    /// upcaster or rule sees it. An event whose hash does not match its content makes reading
    /// fail with an <see cref="UnverifiedException"/>. Defaults to <see langword="true"/>.
    /// </summary>
    /// <remarks>
    /// Checking a hash takes about a microsecond per event, so there is rarely a reason to turn it
    /// off, and an event that was changed after it had been written goes unnoticed then. Turning
    /// it off contradicts <see cref="SignatureVerificationKey"/>, since checking a signature
    /// includes checking the hash.
    /// </remarks>
    public bool IsHashVerificationEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the key to check the signature of every event the store reads with, besides
    /// its hash, as an Ed25519 public key in the PKIX format, which takes 44 bytes. An event
    /// without a signature, or with one that does not match the key, makes reading fail with an
    /// <see cref="UnverifiedException"/>. Defaults to <see langword="null"/>, which checks no
    /// signatures.
    /// </summary>
    /// <remarks>
    /// The database signs events only if it runs with a signing key, and it signs them when it
    /// hands them out, with the key it has at that moment. After the key is rotated, hand over the
    /// new verification key. In Base64, a key in the PKIX format is what a PEM file of the public
    /// key holds between its first and its last line.
    /// </remarks>
    public byte[]? SignatureVerificationKey { get; set; }
}
