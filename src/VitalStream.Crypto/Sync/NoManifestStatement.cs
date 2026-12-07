// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Crypto.Sync;

/// <summary>
/// The queue-signing key's statement that the server holds no manifest for an account at a given time, in answer to one
/// phone request: <c>Ed25519(qsk, canon("VS1", "no-manifest", 2, user_id, issued_at_ms, challenge))</c>, with the 32 random
/// bytes the phone sent. A phone starts a new account's manifest slot only with this statement, verified against its
/// pinned QSK, its own challenge and its own clock, so a statement recorded earlier cannot be replayed to it. No HTTP
/// status can stand in for it,
/// and someone who can write the database but does not hold the QSK cannot make one.
/// </summary>
public static class NoManifestStatement
{
    /// <summary>The length of the phone's challenge; any other length is refused.</summary>
    public const int ChallengeSize = 32;

    /// <summary>How far the statement's time may lie from the verifier's clock, either way.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Signs the statement that the server holds no manifest for <paramref name="userId"/> at <paramref name="issuedAtMs"/>,
    /// in answer to <paramref name="challenge"/>.
    /// </summary>
    public static byte[] Sign(Key queueSigningKey, Guid userId, long issuedAtMs, ReadOnlySpan<byte> challenge)
    {
        SigningKeys.RequireEd25519(queueSigningKey);
        if (challenge.Length != ChallengeSize)
        {
            throw new ArgumentException("The challenge must be 32 bytes.", nameof(challenge));
        }

        return SigningKeys.Algorithm.Sign(queueSigningKey, Message(userId, issuedAtMs, challenge));
    }

    /// <summary>
    /// True when <paramref name="signature"/> is the QSK's statement for this account, time and challenge, and that time
    /// lies within <see cref="MaxAge"/> of <paramref name="now"/>.
    /// </summary>
    public static bool Verify(
        ReadOnlySpan<byte> queueSigningPublicKey,
        Guid userId,
        long issuedAtMs,
        ReadOnlySpan<byte> challenge,
        ReadOnlySpan<byte> signature,
        DateTimeOffset now) =>
        challenge.Length == ChallengeSize
        && Math.Abs(now.ToUnixTimeMilliseconds() - issuedAtMs) <= (long)MaxAge.TotalMilliseconds
        && SigningKeys.Verify(queueSigningPublicKey, Message(userId, issuedAtMs, challenge), signature);

    internal static byte[] Message(Guid userId, long issuedAtMs, ReadOnlySpan<byte> challenge) =>
        new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.NoManifestLabel)
            .Add(PhoneManifest.Version)
            .Add(userId)
            .Add(issuedAtMs)
            .Add(challenge)
            .ToArray();
}
