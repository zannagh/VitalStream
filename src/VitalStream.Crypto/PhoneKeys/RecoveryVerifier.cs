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

    /// <summary>Whether <paramref name="code"/> gives <paramref name="verifier"/>, compared in constant time.</summary>
    public static bool Matches(ReadOnlySpan<byte> code, Guid userId, Guid recoveryId, ReadOnlySpan<byte> verifier) =>
        code.Length == CodeSize && CryptographicOperations.FixedTimeEquals(Derive(code, userId, recoveryId), verifier);
}
