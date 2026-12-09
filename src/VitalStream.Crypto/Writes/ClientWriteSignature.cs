// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.Writes;

/// <summary>
/// A write client's own Ed25519 signature over each write it asks for, on an account whose phone holds the keys (docs/
/// phone-keys.md, vector <c>vs1/client-write.json</c>). The phone checks it against the signing key in the grant it signed
/// for the client, so the server can neither make up a write nor change one:
/// <c>canon("VS1", "client-write", 1, user_id, credential_id, idempotency_key, "create", type, start_us, end_us,
/// value_bits, unit, cycle_start, signed_at_ms)</c> for a new sample, and
/// <c>canon("VS1", "client-write", 1, user_id, credential_id, idempotency_key, "delete", sample_uuid, signed_at_ms)</c>
/// for a deletion. <c>value_bits</c> are the IEEE 754 bits of the value (negative zero as zero), <c>unit</c> is empty when
/// none is given, and <c>cycle_start</c> is <c>"true"</c>, <c>"false"</c> or empty.
/// </summary>
public static class ClientWriteSignature
{
    public const long Version = 1;

    /// <summary>How far the signing time may be from the server's clock when the write is queued.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    /// <summary>Whether <paramref name="publicKey"/> may be a write client's signing key: 32 bytes, canonical, not of small order.</summary>
    public static bool IsAcceptableKey(ReadOnlySpan<byte> publicKey) => PublicKeyRules.IsAcceptableEd25519(publicKey);

    /// <summary>The message a client signs for a new sample.</summary>
    /// <exception cref="ArgumentException">The value is NaN or infinite: such a write is never signed (its bits could
    /// carry any NaN payload), and the server refuses it at intake.</exception>
    public static byte[] CreateMessage(ClientWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);
        if (!double.IsFinite(write.Value))
        {
            throw new ArgumentException("Only a finite value is signed.", nameof(write));
        }

        return Head(write, WriteItemSigner.Create)
            .Add(write.Type)
            .Add(write.StartUs)
            .Add(write.EndUs)
            .Add(BitConverter.DoubleToInt64Bits(write.Value + 0.0))
            .Add(write.Unit ?? string.Empty)
            .Add(write.CycleStart switch { true => "true", false => "false", null => string.Empty })
            .Add(write.SignedAtMs)
            .ToArray();
    }

    public static byte[] DeleteMessage(Guid userId, Guid credentialId, string idempotencyKey, Guid sampleUuid, long signedAtMs) =>
        new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.ClientWriteLabel)
            .Add(Version)
            .Add(userId)
            .Add(credentialId)
            .Add(idempotencyKey)
            .Add(WriteItemSigner.Delete)
            .Add(sampleUuid)
            .Add(signedAtMs)
            .ToArray();

    public static byte[] Sign(Key signingKey, byte[] message)
    {
        SigningKeys.RequireEd25519(signingKey);
        return SigningKeys.Algorithm.Sign(signingKey, message);
    }

    /// <summary>Whether <paramref name="signature"/> is the client's over <paramref name="message"/>, signed within <see cref="Window"/> of now.</summary>
    public static bool IsValid(byte[] signingPublicKey, byte[] message, long signedAtMs, byte[]? signature, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(signingPublicKey);
        ArgumentNullException.ThrowIfNull(message);
        return signature is { Length: 64 }
            && Math.Abs(now.ToUnixTimeMilliseconds() - signedAtMs) <= (long)Window.TotalMilliseconds
            && SigningKeys.Verify(signingPublicKey, message, signature);
    }

    private static CanonicalWriter Head(ClientWrite write, string operation) =>
        new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.ClientWriteLabel)
            .Add(Version)
            .Add(write.UserId)
            .Add(write.CredentialId)
            .Add(write.IdempotencyKey)
            .Add(operation);
}
