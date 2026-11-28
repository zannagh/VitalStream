// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.Sync;

/// <summary>
/// The queue-signing key's statement, made for every sync, that a manifest is the account's current one:
/// <c>Ed25519(qsk, canon("VS1", "sync-fresh", user_id, SHA-256(signed_manifest), issued_at_ms))</c>. Someone who can
/// write the database but does not hold the QSK cannot make one, so they cannot hand a phone an older, validly signed
/// manifest (from before a rotation) as current. The phone checks the signature against its pinned QSK and the time
/// against its own clock.
/// </summary>
public static class SyncFreshness
{
    public static byte[] Sign(Key queueSigningKey, Guid userId, ReadOnlySpan<byte> signedManifest, long issuedAtMs)
    {
        SigningKeys.RequireEd25519(queueSigningKey);
        return SigningKeys.Algorithm.Sign(queueSigningKey, Message(userId, signedManifest, issuedAtMs));
    }

    /// <summary>
    /// True when <paramref name="signature"/> is the QSK's statement for this manifest and time, and that time lies within
    /// <paramref name="maxAge"/> of <paramref name="now"/> (either way, for clock skew).
    /// </summary>
    public static bool Verify(
        ReadOnlySpan<byte> queueSigningPublicKey,
        Guid userId,
        ReadOnlySpan<byte> signedManifest,
        long issuedAtMs,
        ReadOnlySpan<byte> signature,
        DateTimeOffset now,
        TimeSpan maxAge) =>
        Math.Abs(now.ToUnixTimeMilliseconds() - issuedAtMs) <= (long)maxAge.TotalMilliseconds
        && SigningKeys.Verify(queueSigningPublicKey, Message(userId, signedManifest, issuedAtMs), signature);

    internal static byte[] Message(Guid userId, ReadOnlySpan<byte> signedManifest, long issuedAtMs) =>
        new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.SyncFreshnessLabel)
            .Add(userId)
            .Add(SHA256.HashData(signedManifest))
            .Add(issuedAtMs)
            .ToArray();
}
