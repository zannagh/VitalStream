// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// Where a signed phone manifest sits in its account's chain: the account, its counter, and the SHA-256 of the manifest
/// before it (field 8, empty for the genesis). Read without checking any signature: enough to walk a stored chain back
/// from a head someone vouches for, never to accept a manifest.
/// </summary>
public sealed record PhoneManifestLink(Guid UserId, long Counter, byte[] PreviousHash)
{
    /// <summary>Reads the link of <paramref name="signed"/>, strictly encoded.</summary>
    /// <exception cref="PhoneManifestException">Malformed, an unknown version, or the old format.</exception>
    public static PhoneManifestLink Read(ReadOnlySpan<byte> signed)
    {
        var (manifest, _, _, _) = PhoneManifestCodec.Parse(signed);
        return new PhoneManifestLink(manifest.UserId, manifest.Counter, manifest.PreviousHash);
    }

    public override string ToString() => nameof(PhoneManifestLink);
}
