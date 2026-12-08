// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// The pinned phone's removal of a passkey: an Ed25519 signature with its upload key over
/// <c>canon("VS1", "passkey-removal", 2, account, passkey, atMs)</c> (vector <c>vs1/passkey-removal.json</c>), so a copied
/// device token alone cannot remove passkeys.
/// </summary>
public static class PasskeyRemovalSignature
{
    /// <summary>How far the signing time may be from the server's clock.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    public static byte[] Message(Guid userId, Guid passkeyId, long atMs) =>
        new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.PasskeyRemovalLabel)
            .Add(PhoneManifest.Version)
            .Add(userId)
            .Add(passkeyId)
            .Add(atMs)
            .ToArray();

    /// <summary>Whether <paramref name="signature"/> is the upload key's over this removal, signed within <see cref="Window"/> of now.</summary>
    public static bool IsValid(byte[] uploadPublicKey, Guid userId, Guid passkeyId, long atMs, byte[]? signature, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(uploadPublicKey);
        return signature is { Length: 64 }
            && Math.Abs(now.ToUnixTimeMilliseconds() - atMs) <= (long)Window.TotalMilliseconds
            && SigningKeys.Verify(uploadPublicKey, Message(userId, passkeyId, atMs), signature);
    }
}
