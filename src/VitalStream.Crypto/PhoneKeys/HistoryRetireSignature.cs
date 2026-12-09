// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// The pinned phone's word that it uploaded a group's history again under the group's current epoch: an Ed25519
/// signature with its upload key over <c>canon("VS1", "history-retire", 3, account, retirement, group, group_epoch,
/// key_epoch, count, high_water_seq, atMs)</c> (vector <c>vs1/history-retire.json</c>). It binds exactly what the phone
/// saw: how many samples are left under older epochs and the group's newest change number. The server retires them only
/// while both still hold, and takes each retirement id once.
/// </summary>
public static class HistoryRetireSignature
{
    /// <summary>The message's version: 3, the first a phone signs (2 never shipped and bound less).</summary>
    public const long Version = 3;

    /// <summary>How far the signing time may be from the server's clock.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    public static byte[] Message(Guid userId, HistoryRetirementTerms terms)
    {
        ArgumentNullException.ThrowIfNull(terms);
        return new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.HistoryRetireLabel)
            .Add(Version)
            .Add(userId)
            .Add(terms.RetirementId)
            .AddAscii(terms.Group)
            .Add(terms.GroupEpoch)
            .Add(terms.KeyEpoch)
            .Add(terms.Count)
            .Add(terms.HighWaterSeq)
            .Add(terms.AtMs)
            .ToArray();
    }

    /// <summary>Whether <paramref name="signature"/> is the upload key's over these terms, signed within <see cref="Window"/> of now.</summary>
    public static bool IsValid(byte[] uploadPublicKey, Guid userId, HistoryRetirementTerms terms, byte[]? signature, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(uploadPublicKey);
        ArgumentNullException.ThrowIfNull(terms);
        return signature is { Length: 64 }
            && Math.Abs(now.ToUnixTimeMilliseconds() - terms.AtMs) <= (long)Window.TotalMilliseconds
            && SigningKeys.Verify(uploadPublicKey, Message(userId, terms), signature);
    }
}
