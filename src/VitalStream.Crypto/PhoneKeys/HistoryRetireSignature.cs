// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// The pinned phone's word that it uploaded a group's history again under the group's current epoch: an Ed25519
/// signature with its upload key over <c>canon("VS1", "history-retire", 2, account, group, group_epoch, atMs)</c> (vector
/// <c>vs1/history-retire.json</c>). The server then retires that group's rows under older epochs.
/// </summary>
public static class HistoryRetireSignature
{
    /// <summary>How far the signing time may be from the server's clock.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    public static byte[] Message(Guid userId, string group, long groupEpoch, long atMs) =>
        new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.HistoryRetireLabel)
            .Add(PhoneManifest.Version)
            .Add(userId)
            .AddAscii(group)
            .Add(groupEpoch)
            .Add(atMs)
            .ToArray();

    /// <summary>Whether <paramref name="signature"/> is the upload key's over this retirement, signed within <see cref="Window"/> of now.</summary>
    public static bool IsValid(byte[] uploadPublicKey, Guid userId, string group, long groupEpoch, long atMs, byte[]? signature, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(uploadPublicKey);
        ArgumentNullException.ThrowIfNull(group);
        return signature is { Length: 64 }
            && Math.Abs(now.ToUnixTimeMilliseconds() - atMs) <= (long)Window.TotalMilliseconds
            && SigningKeys.Verify(uploadPublicKey, Message(userId, group, groupEpoch, atMs), signature);
    }
}
