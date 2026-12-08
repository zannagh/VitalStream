// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// The pinned phone's handoff of its keys to a new phone: an Ed25519 signature with its upload key over
/// <c>canon("VS1", "phone-handoff", 2, account, handoff id, new device id, new upload key, SHA-256(canon(enc, ciphertext)), atMs)</c>
/// (vector <c>vs1/phone-handoff.json</c>). The new device and its upload key come from the new phone's QR code, which the
/// owner compared on the old phone; the change 3 that follows must name that upload key and this handoff.
/// </summary>
public static class PhoneHandoffSignature
{
    /// <summary>How far the signing time may be from the server's clock.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    public static byte[] Message(Guid userId, Guid handoffId, Guid toDeviceId, byte[] toUploadKey, byte[] enc, byte[] ciphertext, long atMs) =>
        new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.PhoneHandoffLabel)
            .Add(PhoneManifest.Version)
            .Add(userId)
            .Add(handoffId)
            .Add(toDeviceId)
            .Add(toUploadKey)
            .Add(SHA256.HashData(new CanonicalWriter().Add(enc).Add(ciphertext).ToArray()))
            .Add(atMs)
            .ToArray();

    /// <summary>Whether <paramref name="signature"/> is the upload key's over this handoff, signed within <see cref="Window"/> of now.</summary>
    public static bool IsValid(
        byte[] uploadPublicKey, Guid userId, Guid handoffId, Guid toDeviceId, byte[] toUploadKey, byte[] enc, byte[] ciphertext, long atMs,
        byte[]? signature, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(uploadPublicKey);
        return signature is { Length: 64 }
            && Math.Abs(now.ToUnixTimeMilliseconds() - atMs) <= (long)Window.TotalMilliseconds
            && SigningKeys.Verify(uploadPublicKey, Message(userId, handoffId, toDeviceId, toUploadKey, enc, ciphertext, atMs), signature);
    }
}
