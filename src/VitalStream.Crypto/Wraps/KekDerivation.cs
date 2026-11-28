// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// Key-encryption keys, each from HKDF-SHA256 with its own <c>info</c> label, so no two purposes share an output:
/// <list type="bullet">
/// <item>passphrase: <c>HKDF(ikm = Argon2id(NFC(passphrase), salt), salt = pepper, info = canon("VS1", "pw", wrap_id))</c></item>
/// <item>recovery code: <c>HKDF(ikm = code, salt = none, info = canon("VS1", "recovery", wrap_id))</c></item>
/// <item>API credential: <c>HKDF(ikm = secret, salt = none, info = canon("VS1", "kek", credential_id))</c></item>
/// </list>
/// </summary>
internal static class KekDerivation
{
    public const int SaltSize = 16;

    public const int MinCredentialSecretSize = 32;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static void FromPassphrase(
        string passphrase,
        ReadOnlySpan<byte> salt,
        KdfParameters parameters,
        Pepper pepper,
        Guid wrapId,
        Span<byte> kek)
    {
        ArgumentNullException.ThrowIfNull(passphrase);
        ArgumentNullException.ThrowIfNull(pepper);
        parameters.EnsureAllowed();
        Span<byte> stretched = stackalloc byte[WrapAead.KeySize];
        Span<byte> pepperBytes = stackalloc byte[Pepper.Size];
        try
        {
            pepper.CopyTo(pepperBytes);
            Argon2id(passphrase, salt, parameters, stretched);
            HKDF.DeriveKey(HashAlgorithmName.SHA256, stretched, kek, pepperBytes, Info(Vs1Suite.PassphraseLabel, wrapId));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(stretched);
            CryptographicOperations.ZeroMemory(pepperBytes);
        }
    }

    public static void FromRecoveryCode(RecoveryCode code, Guid wrapId, Span<byte> kek)
    {
        ArgumentNullException.ThrowIfNull(code);
        HKDF.DeriveKey(HashAlgorithmName.SHA256, code.Bytes, kek, [], Info(Vs1Suite.RecoveryLabel, wrapId));
    }

    public static void FromCredential(ReadOnlySpan<byte> secret, Guid credentialId, Span<byte> output, string label)
    {
        if (secret.Length < MinCredentialSecretSize)
        {
            throw new ArgumentException("A credential secret has at least 256 bits.", nameof(secret));
        }

        HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, output, [], Info(label, credentialId));
    }

    /// <summary>
    /// Argon2id (RFC 9106, version 0x13) through libsodium <c>crypto_pwhash</c>, over the NFC UTF-8 passphrase. An
    /// empty passphrase or one with unpaired surrogates fails like a wrong one, with <see cref="CryptographicException"/>.
    /// </summary>
    internal static void Argon2id(string passphrase, ReadOnlySpan<byte> salt, KdfParameters parameters, Span<byte> output)
    {
        if (salt.Length != SaltSize)
        {
            throw new CryptographicException(WrapAead.Failed);
        }

        var password = PassphraseBytes(passphrase);
        try
        {
            var argon2 = new Argon2Parameters
            {
                DegreeOfParallelism = parameters.Parallelism,
                MemorySize = parameters.MemoryKib,
                NumberOfPasses = parameters.Iterations,
            };
            PasswordBasedKeyDerivationAlgorithm.Argon2id(in argon2).DeriveBytes(password, salt, output);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
        }
    }

    private static byte[] PassphraseBytes(string passphrase)
    {
        try
        {
            var bytes = StrictUtf8.GetBytes(passphrase.Normalize(NormalizationForm.FormC));
            return bytes.Length > 0 ? bytes : throw new CryptographicException(WrapAead.Failed);
        }
        catch (ArgumentException)
        {
            // Normalize and the strict encoder both reject unpaired surrogates with an ArgumentException subtype.
            throw new CryptographicException(WrapAead.Failed);
        }
    }

    private static byte[] Info(string label, Guid id) =>
        new CanonicalWriter().Add(Vs1Suite.Name).Add(label).Add(id).ToArray();
}
