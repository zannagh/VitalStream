// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// Wraps of the root key under the passphrase (Argon2id, then HKDF with the pepper as salt) and under the recovery
/// code (HKDF, no pepper). The KDF parameters, the pepper id and the wrap's row are bound into the AAD, and an
/// unwrap refuses KDF parameters outside <see cref="KdfParameters"/>' range before running Argon2id.
/// </summary>
public static class RootKeyWraps
{
    /// <summary>Wraps the root key under a passphrase with <see cref="KdfParameters.Default"/> and a fresh salt.</summary>
    public static WrappedKey WrapWithPassphrase(RootKey rootKey, WrapHeader header, string passphrase, Pepper pepper) =>
        WrapWithPassphrase(rootKey, header, passphrase, pepper, KdfParameters.Default, RandomNumberGenerator.GetBytes(KekDerivation.SaltSize), nonce: null);

    /// <summary>
    /// Wraps the root key under a passphrase with the given parameters and a fresh salt. Parameters outside the range an
    /// unwrap accepts are refused, so no wrap is written that could never be opened again.
    /// </summary>
    /// <exception cref="CryptographicException">The parameters are outside the allowed range.</exception>
    public static WrappedKey WrapWithPassphrase(RootKey rootKey, WrapHeader header, string passphrase, Pepper pepper, KdfParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        parameters.EnsureAllowed();
        var salt = RandomNumberGenerator.GetBytes(KekDerivation.SaltSize);
        return WrapWithPassphrase(rootKey, header, passphrase, pepper, parameters, salt, nonce: null);
    }

    /// <summary>Unwraps the root key with the KDF parameters stored with the wrap and the pepper its pepper id names.</summary>
    /// <exception cref="CryptographicException">The parameters are out of range, or the wrap does not open.</exception>
    public static RootKey UnwrapWithPassphrase(WrapHeader header, string passphrase, KdfParameters parameters, Pepper pepper, WrappedKey wrapped)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(pepper);
        ArgumentNullException.ThrowIfNull(wrapped);
        Span<byte> kek = stackalloc byte[WrapAead.KeySize];
        try
        {
            KekDerivation.FromPassphrase(passphrase, wrapped.Salt, parameters, pepper, header.WrapId, kek);
            return Open(kek, PassphraseAad(header, parameters, pepper), wrapped);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    /// <summary>
    /// Unwraps like <see cref="UnwrapWithPassphrase"/>, but tells a wrong passphrase apart: false only when the wrap
    /// fails authentication. Parameters out of range, a malformed wrap and Argon2id failures (such as an allocation
    /// that fails) still throw, so a caller counting wrong guesses does not count them.
    /// </summary>
    /// <exception cref="CryptographicException">The parameters are out of range, the wrap is malformed, or Argon2id failed.</exception>
    public static bool TryUnwrapWithPassphrase(
        WrapHeader header,
        string passphrase,
        KdfParameters parameters,
        Pepper pepper,
        WrappedKey wrapped,
        [NotNullWhen(true)] out RootKey? rootKey)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(pepper);
        ArgumentNullException.ThrowIfNull(wrapped);
        rootKey = null;
        Span<byte> kek = stackalloc byte[WrapAead.KeySize];
        Span<byte> raw = stackalloc byte[RootKey.Size];
        try
        {
            KekDerivation.FromPassphrase(passphrase, wrapped.Salt, parameters, pepper, header.WrapId, kek);
            if (!WrapAead.TryOpenWithKek(kek, PassphraseAad(header, parameters, pepper), wrapped, raw))
            {
                return false;
            }

            rootKey = RootKey.FromBytes(raw);
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    /// <summary>Unwraps with the recovery code; false only when the wrap fails authentication (another code).</summary>
    /// <exception cref="CryptographicException">The wrap is malformed.</exception>
    public static bool TryUnwrapWithRecoveryCode(WrapHeader header, RecoveryCode code, WrappedKey wrapped, [NotNullWhen(true)] out RootKey? rootKey)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(wrapped);
        rootKey = null;
        Span<byte> kek = stackalloc byte[WrapAead.KeySize];
        Span<byte> raw = stackalloc byte[RootKey.Size];
        try
        {
            KekDerivation.FromRecoveryCode(code, header.WrapId, kek);
            if (!WrapAead.TryOpenWithKek(kek, RecoveryAad(header), wrapped, raw))
            {
                return false;
            }

            rootKey = RootKey.FromBytes(raw);
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    public static WrappedKey WrapWithRecoveryCode(RootKey rootKey, WrapHeader header, RecoveryCode code) =>
        WrapWithRecoveryCode(rootKey, header, code, nonce: null);

    /// <summary>Unwraps the root key with the recovery code.</summary>
    /// <exception cref="CryptographicException">The wrap does not open under this code.</exception>
    public static RootKey UnwrapWithRecoveryCode(WrapHeader header, RecoveryCode code, WrappedKey wrapped)
    {
        ArgumentNullException.ThrowIfNull(header);
        Span<byte> kek = stackalloc byte[WrapAead.KeySize];
        try
        {
            KekDerivation.FromRecoveryCode(code, header.WrapId, kek);
            return Open(kek, RecoveryAad(header), wrapped);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    internal static WrappedKey WrapWithPassphrase(
        RootKey rootKey,
        WrapHeader header,
        string passphrase,
        Pepper pepper,
        KdfParameters parameters,
        byte[] salt,
        byte[]? nonce)
    {
        ArgumentNullException.ThrowIfNull(header);
        Span<byte> kek = stackalloc byte[WrapAead.KeySize];
        try
        {
            KekDerivation.FromPassphrase(passphrase, salt, parameters, pepper, header.WrapId, kek);
            return Seal(rootKey, kek, salt, PassphraseAad(header, parameters, pepper), nonce);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    internal static WrappedKey WrapWithRecoveryCode(RootKey rootKey, WrapHeader header, RecoveryCode code, byte[]? nonce)
    {
        ArgumentNullException.ThrowIfNull(header);
        Span<byte> kek = stackalloc byte[WrapAead.KeySize];
        try
        {
            KekDerivation.FromRecoveryCode(code, header.WrapId, kek);
            return Seal(rootKey, kek, salt: null, RecoveryAad(header), nonce);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    internal static byte[] PassphraseAad(WrapHeader header, KdfParameters parameters, Pepper pepper) =>
        WrapAad.Build(header, WrapAad.PassphraseKind, WrapAad.RootTarget, 0, parameters.ToField(), pepper.Id);

    internal static byte[] RecoveryAad(WrapHeader header) =>
        WrapAad.Build(header, WrapAad.RecoveryKind, WrapAad.RootTarget, 0, KdfParameters.HkdfField, string.Empty);

    private static WrappedKey Seal(RootKey rootKey, ReadOnlySpan<byte> kek, byte[]? salt, byte[] aad, byte[]? nonce)
    {
        ArgumentNullException.ThrowIfNull(rootKey);
        Span<byte> raw = stackalloc byte[RootKey.Size];
        try
        {
            rootKey.Export(raw);
            return WrapAead.SealWithKek(kek, salt, aad, raw, nonce);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    private static RootKey Open(ReadOnlySpan<byte> kek, byte[] aad, WrappedKey wrapped)
    {
        Span<byte> raw = stackalloc byte[RootKey.Size];
        try
        {
            WrapAead.OpenWithKek(kek, aad, wrapped, raw);
            return RootKey.FromBytes(raw);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }
}
