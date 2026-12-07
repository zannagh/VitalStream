// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>Reads and writes <c>canon(body, signature)</c>. Reading is strict: one manifest has exactly one encoding.</summary>
internal static class PhoneManifestCodec
{
    public static byte[] Encode(byte[] body, byte[] signature) => new CanonicalWriter().Add(body).Add(signature).ToArray();

    /// <summary>
    /// Reads <c>canon(body, signature)</c>, or <c>canon(body, signature, co-signature)</c> for a routine rotation (change
    /// 3) that the pinned phone's upload key co-signed; a co-signature on any other change is malformed.
    /// </summary>
    /// <exception cref="PhoneManifestException">Malformed, an unknown version, or the old format.</exception>
    public static (PhoneManifest Manifest, byte[] Body, byte[] Signature, byte[] CoSignature) Parse(ReadOnlySpan<byte> signed)
    {
        try
        {
            var outer = new CanonicalReader(signed);
            var body = outer.ReadField().ToArray();
            var signature = outer.ReadField(SigningKeys.SignatureSize).ToArray();
            var coSignature = outer.AtEnd ? [] : outer.ReadField(SigningKeys.SignatureSize).ToArray();
            outer.EnsureEnd();
            var manifest = ParseBody(body);
            var allowed = coSignature.Length == 0 || manifest.Change == KeyChange.Rotation;
            return allowed && manifest.ToBody().AsSpan().SequenceEqual(body)
                ? (manifest, body, signature, coSignature)
                : throw new PhoneManifestException(PhoneManifestRefusal.Malformed);
        }
        catch (CryptographicException e) when (e is not PhoneManifestException)
        {
            throw new PhoneManifestException(PhoneManifestRefusal.Malformed);
        }
    }

    private static PhoneManifest ParseBody(ReadOnlySpan<byte> body)
    {
        var reader = new CanonicalReader(body);
        reader.Expect(Vs1Suite.Name);
        ExpectVersion(ref reader);
        reader.Expect(PhoneManifest.Authority);
        var userId = reader.ReadGuid();
        var keyEpoch = reader.ReadInt64();
        var counter = reader.ReadInt64();
        var signedAt = reader.ReadInt64();
        var previousHash = reader.ReadField().ToArray();
        var change = reader.ReadInt64();
        var identity = reader.ReadField(SigningKeys.PublicKeySize).ToArray();
        var previousIdentity = reader.ReadField().ToArray();
        var previousSignature = reader.ReadField().ToArray();
        var signingPhone = reader.ReadGuid();
        var phones = ReadPhones(reader.ReadField());
        var groups = ReadGroups(reader.ReadField());
        var grants = ReadGrants(reader.ReadField());
        reader.EnsureEnd();
        return new PhoneManifest(
            userId,
            keyEpoch,
            counter,
            signedAt,
            previousHash,
            change is >= 0 and <= (long)KeyChange.TimeCorrection ? (KeyChange)change : throw new PhoneManifestException(PhoneManifestRefusal.Malformed),
            identity,
            previousIdentity,
            previousSignature,
            signingPhone,
            phones,
            groups,
            grants);
    }

    private static void ExpectVersion(ref CanonicalReader reader)
    {
        var label = reader.ReadAscii();
        if (label == Vs1Suite.ManifestLabel)
        {
            throw new PhoneManifestException(PhoneManifestRefusal.Downgrade);
        }

        if (label != Vs1Suite.PhoneManifestLabel)
        {
            throw new PhoneManifestException(PhoneManifestRefusal.Malformed);
        }

        if (reader.ReadInt64() != PhoneManifest.Version)
        {
            throw new PhoneManifestException(PhoneManifestRefusal.UnknownVersion);
        }
    }

    private static List<ManifestPhone> ReadPhones(ReadOnlySpan<byte> encoded)
    {
        var phones = new List<ManifestPhone>();
        var reader = new CanonicalReader(encoded);
        while (!reader.AtEnd)
        {
            phones.Add(new ManifestPhone(
                reader.ReadGuid(),
                reader.ReadField(SigningKeys.PublicKeySize).ToArray(),
                reader.ReadField(SigningKeys.PublicKeySize).ToArray()));
        }

        return phones;
    }

    private static List<ManifestGroupKey> ReadGroups(ReadOnlySpan<byte> encoded)
    {
        var groups = new List<ManifestGroupKey>();
        var reader = new CanonicalReader(encoded);
        while (!reader.AtEnd)
        {
            groups.Add(new ManifestGroupKey(reader.ReadAscii(), reader.ReadInt64(), reader.ReadField(SigningKeys.PublicKeySize).ToArray()));
        }

        return groups;
    }

    private static List<ManifestGrant> ReadGrants(ReadOnlySpan<byte> encoded)
    {
        var grants = new List<ManifestGrant>();
        var reader = new CanonicalReader(encoded);
        while (!reader.AtEnd)
        {
            grants.Add(new ManifestGrant(reader.ReadGuid(), reader.ReadField(SHA256.HashSizeInBytes).ToArray()));
        }

        return grants;
    }
}
