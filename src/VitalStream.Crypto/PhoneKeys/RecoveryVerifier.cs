// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// The recovery code's verifier: <c>HKDF-SHA256(ikm = code, salt = none, info = canon("VS1", "recovery-verify", 2,
/// user_id, recovery_id), 32)</c>. The server keeps it instead of the code, so it can let one recovery through a freeze
/// (docs/phone-keys.md). Its own label: it never equals a key that opens the recovery seal.
/// </summary>
public static class RecoveryVerifier
{
    /// <summary>The length of a recovery code.</summary>
    public const int CodeSize = 20;

    /// <summary>The verifier of <paramref name="code"/> for this account and recovery.</summary>
    /// <exception cref="ArgumentException">The code is not 20 bytes.</exception>
    public static byte[] Derive(ReadOnlySpan<byte> code, Guid userId, Guid recoveryId)
    {
        if (code.Length != CodeSize)
        {
            throw new ArgumentException("A recovery code is 20 bytes.", nameof(code));
        }

        var info = new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.RecoveryVerifierLabel)
            .Add(PhoneManifest.Version)
            .Add(userId)
            .Add(recoveryId)
            .ToArray();
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, code.ToArray(), 32, [], info);
    }

    /// <summary>
    /// A recovering phone's proof that it holds the code, bound to its change 4: <c>HMAC-SHA256(key = verifier,
    /// canon("VS1", "recovery-proof", 2, user_id, recovery_id, SHA-256(manifest)))</c>. The phone derives the verifier from
    /// the code; the server checks the proof with the verifier it keeps. The code itself never leaves the phone.
    /// </summary>
    public static byte[] Proof(ReadOnlySpan<byte> verifier, Guid userId, Guid recoveryId, ReadOnlySpan<byte> manifest)
    {
        var message = new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.RecoveryProofLabel)
            .Add(PhoneManifest.Version)
            .Add(userId)
            .Add(recoveryId)
            .Add(SHA256.HashData(manifest))
            .ToArray();
        return HMACSHA256.HashData(verifier, message);
    }

    /// <summary>Whether <paramref name="proof"/> is the proof for this manifest under <paramref name="verifier"/>, in constant time.</summary>
    public static bool ProofMatches(ReadOnlySpan<byte> verifier, Guid userId, Guid recoveryId, ReadOnlySpan<byte> manifest, ReadOnlySpan<byte> proof) =>
        verifier.Length == 32 && proof.Length == 32
        && CryptographicOperations.FixedTimeEquals(Proof(verifier, userId, recoveryId, manifest), proof);

    /// <summary>
    /// The owner's proof of the code for a move to a new phone, bound to the handoff and its change 3:
    /// <c>HMAC-SHA256(key = verifier, canon("VS1", "phone-change-proof", 2, user, recovery id, handoff id, SHA-256(change 3)))</c>.
    /// Its own label, so a recovery's proof never passes for it, nor this for a recovery's.
    /// </summary>
    public static byte[] PhoneChangeProof(ReadOnlySpan<byte> verifier, Guid userId, Guid recoveryId, Guid handoffId, ReadOnlySpan<byte> manifest)
    {
        var message = new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.PhoneChangeProofLabel)
            .Add(PhoneManifest.Version)
            .Add(userId)
            .Add(recoveryId)
            .Add(handoffId)
            .Add(SHA256.HashData(manifest))
            .ToArray();
        return HMACSHA256.HashData(verifier, message);
    }

    /// <summary>Whether <paramref name="proof"/> is the phone-change proof for this handoff and change 3, in constant time.</summary>
    public static bool PhoneChangeProofMatches(
        ReadOnlySpan<byte> verifier, Guid userId, Guid recoveryId, Guid handoffId, ReadOnlySpan<byte> manifest, ReadOnlySpan<byte> proof) =>
        verifier.Length == 32 && proof.Length == 32
        && CryptographicOperations.FixedTimeEquals(PhoneChangeProof(verifier, userId, recoveryId, handoffId, manifest), proof);

    /// <summary>Whether <paramref name="code"/> gives <paramref name="verifier"/>, compared in constant time.</summary>
    public static bool Matches(ReadOnlySpan<byte> code, Guid userId, Guid recoveryId, ReadOnlySpan<byte> verifier) =>
        code.Length == CodeSize && CryptographicOperations.FixedTimeEquals(Derive(code, userId, recoveryId), verifier);
}
