using System;

namespace ArchitectureKit.Tests;

public static class TestKeys
{
    // What every Ed25519 public key in the PKIX format starts with: the structure of the key and
    // the identifier of the algorithm, 1.3.101.112.
    public const string Ed25519PkixPrefix = "302a300506032b6570032100";

    // The public key of the first test vector of RFC 8032, which is a valid key, but not the one
    // the database signs with.
    public static readonly byte[] AnotherVerificationKey = Convert.FromHexString(Ed25519PkixPrefix + "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a");
}
