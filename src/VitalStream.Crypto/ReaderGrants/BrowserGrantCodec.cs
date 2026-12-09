// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Immutable;
using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.ReaderGrants;

/// <summary>
/// Reads and writes <c>canon(body, signature)</c> of a grant of one kind; any other kind is malformed. Reading is strict:
/// one grant has exactly one encoding.
/// </summary>
internal static class BrowserGrantCodec
{
    public static byte[] Encode(byte[] body, byte[] signature) => new CanonicalWriter().Add(body).Add(signature).ToArray();

    /// <exception cref="BrowserGrantException">Malformed, or an unknown version.</exception>
    public static (GrantFields Grant, byte[] Body, byte[] Signature) Parse(ReadOnlySpan<byte> signed, string kind)
    {
        try
        {
            var outer = new CanonicalReader(signed);
            var body = outer.ReadField().ToArray();
            var signature = outer.ReadField(SigningKeys.SignatureSize).ToArray();
            outer.EnsureEnd();
            var grant = ParseBody(body, kind);
            return grant.ToBody().AsSpan().SequenceEqual(body)
                ? (grant, body, signature)
                : throw new BrowserGrantException(BrowserGrantRefusal.Malformed);
        }
        catch (CryptographicException e) when (e is not BrowserGrantException)
        {
            throw new BrowserGrantException(BrowserGrantRefusal.Malformed);
        }
    }

    private static GrantFields ParseBody(ReadOnlySpan<byte> body, string kind)
    {
        var reader = new CanonicalReader(body);
        reader.Expect(Vs1Suite.Name);
        reader.Expect(Vs1Suite.GrantLabel);
        if (reader.ReadInt64() != BrowserGrant.Version)
        {
            throw new BrowserGrantException(BrowserGrantRefusal.UnknownVersion);
        }

        var userId = reader.ReadGuid();
        var grantId = reader.ReadGuid();
        reader.Expect(kind);
        var access = reader.ReadAscii();
        var keyEpoch = reader.ReadInt64();
        var receiver = ImmutableArray.Create(reader.ReadField(BrowserGrant.ReceiverKeySize));
        var groups = ReadGroups(reader.ReadField());
        var requestId = reader.ReadGuid();
        var issuedAt = reader.ReadInt64();
        var expiresAt = reader.ReadInt64();
        reader.EnsureEnd();
        return new GrantFields(kind, userId, grantId, keyEpoch, receiver, groups, requestId, issuedAt, expiresAt, access);
    }

    private static List<GrantGroup> ReadGroups(ReadOnlySpan<byte> encoded)
    {
        var groups = new List<GrantGroup>();
        var reader = new CanonicalReader(encoded);
        while (!reader.AtEnd)
        {
            groups.Add(new GrantGroup(reader.ReadAscii(), reader.ReadInt64()));
        }

        return groups;
    }
}
