// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// A <see cref="PhoneManifestPin"/> as bytes, the same as the phone's slot file holds it (shared vector
/// <c>vs1/phone-pin.json</c>): canonical fields in declaration order, each list an int64 count followed by its items, the
/// used keys as raw SHA-256 in ascending order. Reading encodes the pin again and refuses any difference, so every pin has
/// exactly one encoding.
/// </summary>
public static class PhoneManifestPinCodec
{
    private const long MaxCount = 1_000_000;

    private static readonly Comparer<byte[]> ByteOrder = Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b));

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static byte[] Encode(PhoneManifestPin pin)
    {
        ArgumentNullException.ThrowIfNull(pin);
        var writer = new CanonicalWriter()
            .Add(pin.UserId).Add(pin.IdentityPublicKey).Add(pin.KeyEpoch).Add(pin.Counter).Add(pin.SignedAtMs).Add(pin.ManifestHash)
            .Add(pin.Phone.PhoneId).Add(pin.Phone.SealingPublicKey).Add(pin.Phone.UploadPublicKey);
        writer.Add((long)pin.Groups.Count);
        foreach (var mark in pin.Groups)
        {
            writer.Add(mark.Group).Add(mark.GroupEpoch).Add(mark.PublicKey).Add(mark.KeyEpoch);
        }

        writer.Add((long)pin.Listed.Count);
        foreach (var key in pin.Listed)
        {
            writer.Add(key.Group).Add(key.GroupEpoch).Add(key.PublicKey);
        }

        writer.Add((long)pin.Grants.Count);
        foreach (var grant in pin.Grants)
        {
            writer.Add(grant.GrantId).Add(grant.Hash);
        }

        writer.Add((long)pin.Recent.Count);
        foreach (var step in pin.Recent)
        {
            WriteStep(writer, step);
        }

        writer.Add(pin.NotBeforeMs is null ? 0L : 1L);
        if (pin.NotBeforeMs is { } notBefore)
        {
            writer.Add(notBefore);
        }

        var used = pin.UsedKeys.Select(Convert.FromHexString).Order(ByteOrder).ToList();
        writer.Add((long)used.Count);
        foreach (var key in used)
        {
            writer.Add(key);
        }

        return writer.ToArray();
    }

    /// <summary>Reads a pin and refuses any bytes that are not exactly its encoding.</summary>
    /// <exception cref="CryptographicException">The bytes are not exactly the encoding of a pin.</exception>
    public static PhoneManifestPin Decode(ReadOnlySpan<byte> encoded)
    {
        var reader = new CanonicalReader(encoded);
        var pin = ReadPin(ref reader);
        reader.EnsureEnd();
        return Encode(pin).AsSpan().SequenceEqual(encoded) ? pin : throw new CryptographicException("The pin is not in its one encoding.");
    }

    private static void WriteStep(CanonicalWriter writer, ManifestStep step)
    {
        writer.Add(step.Counter).Add(step.SignedAtMs).Add((long)step.Change)
            .Add(step.IdentityChanged ? 1L : 0L).Add(step.PhoneChanged ? 1L : 0L);
        writer.Add((long)step.GroupsChanged.Count);
        foreach (var group in step.GroupsChanged)
        {
            writer.Add(group);
        }

        writer.Add((long)step.GrantsAdded.Count);
        foreach (var grant in step.GrantsAdded)
        {
            writer.Add(grant);
        }

        writer.Add((long)step.GrantsRemoved.Count);
        foreach (var grant in step.GrantsRemoved)
        {
            writer.Add(grant);
        }
    }

    private static PhoneManifestPin ReadPin(ref CanonicalReader reader)
    {
        var (userId, identity) = (reader.ReadGuid(), reader.ReadField().ToArray());
        var (keyEpoch, counter, signedAt) = (reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64());
        var hash = reader.ReadField().ToArray();
        var phone = new ManifestPhone(reader.ReadGuid(), reader.ReadField().ToArray(), reader.ReadField().ToArray());
        var groups = new List<GroupKeyMark>();
        for (var i = ReadCount(ref reader); i > 0; i--)
        {
            groups.Add(new GroupKeyMark(ReadText(ref reader), reader.ReadInt64(), reader.ReadField().ToArray(), reader.ReadInt64()));
        }

        var listed = new List<ManifestGroupKey>();
        for (var i = ReadCount(ref reader); i > 0; i--)
        {
            listed.Add(new ManifestGroupKey(ReadText(ref reader), reader.ReadInt64(), reader.ReadField().ToArray()));
        }

        var grants = new List<ManifestGrant>();
        for (var i = ReadCount(ref reader); i > 0; i--)
        {
            grants.Add(new ManifestGrant(reader.ReadGuid(), reader.ReadField().ToArray()));
        }

        var recent = new List<ManifestStep>();
        for (var i = ReadCount(ref reader); i > 0; i--)
        {
            recent.Add(ReadStep(ref reader));
        }

        var notBefore = ReadCount(ref reader) switch
        {
            0 => (long?)null,
            1 => reader.ReadInt64(),
            _ => throw new CryptographicException("A pin has at most one lower bound."),
        };
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (var i = ReadCount(ref reader); i > 0; i--)
        {
            used.Add(Convert.ToHexStringLower(reader.ReadField()));
        }

        return new PhoneManifestPin(userId, identity, keyEpoch, counter, signedAt, hash, phone, groups, listed, grants, recent, notBefore, used);
    }

    private static ManifestStep ReadStep(ref CanonicalReader reader)
    {
        var (counter, signedAt) = (reader.ReadInt64(), reader.ReadInt64());
        var change = reader.ReadInt64();
        if (change is < (long)KeyChange.None or > (long)KeyChange.TimeCorrection)
        {
            throw new CryptographicException("Unknown change.");
        }

        var (identity, phone) = (ReadFlag(ref reader), ReadFlag(ref reader));
        var groups = new List<string>();
        for (var i = ReadCount(ref reader); i > 0; i--)
        {
            groups.Add(ReadText(ref reader));
        }

        var added = new List<Guid>();
        for (var i = ReadCount(ref reader); i > 0; i--)
        {
            added.Add(reader.ReadGuid());
        }

        var removed = new List<Guid>();
        for (var i = ReadCount(ref reader); i > 0; i--)
        {
            removed.Add(reader.ReadGuid());
        }

        return new ManifestStep(counter, signedAt, (KeyChange)change, identity, phone, groups, added, removed);
    }

    private static long ReadCount(ref CanonicalReader reader)
    {
        var count = reader.ReadInt64();
        return count is >= 0 and <= MaxCount ? count : throw new CryptographicException("A list count is out of range.");
    }

    private static bool ReadFlag(ref CanonicalReader reader) => reader.ReadInt64() switch
    {
        0 => false,
        1 => true,
        _ => throw new CryptographicException("A flag is neither 0 nor 1."),
    };

    private static string ReadText(ref CanonicalReader reader)
    {
        try
        {
            return StrictUtf8.GetString(reader.ReadField());
        }
        catch (DecoderFallbackException exception)
        {
            throw new CryptographicException("A name is not UTF-8.", exception);
        }
    }
}
