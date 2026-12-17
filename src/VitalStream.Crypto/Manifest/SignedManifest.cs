// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.Manifest;

/// <summary>
/// The signed form of a manifest (once stored in <c>users.manifest</c>, now only in old backups and phone handovers):
/// <c>canon(body, ed25519_signature)</c>. Parsing is strict: the body must re-encode to exactly the bytes that were signed.
/// </summary>
internal static class SignedManifest
{
    public static byte[] Encode(byte[] body, byte[] signature) =>
        new CanonicalWriter().Add(body).Add(signature).ToArray();

    /// <exception cref="CryptographicException">The bytes are not a well-formed signed manifest.</exception>
    public static (KeyManifest Manifest, byte[] Body, byte[] Signature) Parse(ReadOnlySpan<byte> signedManifest)
    {
        var outer = new CanonicalReader(signedManifest);
        var body = outer.ReadField().ToArray();
        var signature = outer.ReadField(SigningKeys.SignatureSize).ToArray();
        outer.EnsureEnd();

        var reader = new CanonicalReader(body);
        reader.Expect(Vs1Suite.Name);
        reader.Expect(Vs1Suite.ManifestLabel);
        var userId = reader.ReadGuid();
        var keyEpoch = reader.ReadInt64();
        var counter = reader.ReadInt64();
        var identity = reader.ReadField(SigningKeys.PublicKeySize).ToArray();
        var queueSigning = reader.ReadField(SigningKeys.PublicKeySize).ToArray();
        var groups = ReadGroups(reader.ReadField());
        var previous = reader.ReadField();
        byte[]? previousKey = previous.IsEmpty ? null : previous.ToArray();
        var previousSignature = reader.ReadField();
        byte[]? previousSig = previousSignature.IsEmpty ? null : previousSignature.ToArray();
        var forCause = reader.ReadInt64();
        reader.EnsureEnd();
        if (forCause is not (0 or 1))
        {
            throw new CryptographicException("The encoding is malformed.");
        }

        var manifest = new KeyManifest(userId, keyEpoch, counter, identity, queueSigning, groups, previousKey, previousSig, forCause == 1);
        if (!manifest.ToBody().AsSpan().SequenceEqual(body))
        {
            throw new CryptographicException("The encoding is malformed.");
        }

        return (manifest, body, signature);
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
}
