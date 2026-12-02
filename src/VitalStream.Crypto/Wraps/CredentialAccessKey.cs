// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// An API credential's access key: 256 random bits that wrap the group keys the credential was granted. It is stored
/// twice: wrapped under the credential KEK, <c>HKDF-SHA256(secret, info = canon("VS1", "kek", credential_id))</c>, so
/// the secret opens it, and sealed under the root key, so an unlocked session can wrap a rotated group key for the
/// credential without its secret. The root key already opens every group key, so the second copy gives an unlocked
/// session nothing it lacks; it gives no way to act as the credential, whose verifier needs the secret. The access
/// wrap's AAD names target <c>access</c>, which is no group name, so it cannot be swapped with a group wrap.
/// </summary>
public sealed class CredentialAccessKey : IDisposable
{
    public const int Size = 32;

    /// <summary>The <c>target</c> field of the access wrap's AAD.</summary>
    public const string AccessTarget = "access";

    private readonly byte[] bytes;

    private CredentialAccessKey(byte[] bytes) => this.bytes = bytes;

    internal ReadOnlySpan<byte> Bytes => bytes;

    public static CredentialAccessKey Create() => new(RandomNumberGenerator.GetBytes(Size));

    /// <summary>Opens the access wrap with the presented secret; the header's wrap id is the credential id.</summary>
    /// <exception cref="CryptographicException">The wrap does not open under this secret, account and credential.</exception>
    public static CredentialAccessKey OpenWithSecret(WrapHeader header, ReadOnlySpan<byte> secret, WrappedKey wrapped)
    {
        ArgumentNullException.ThrowIfNull(header);
        var opened = new byte[Size];
        Span<byte> kek = stackalloc byte[WrapAead.KeySize];
        try
        {
            KekDerivation.FromCredential(secret, header.WrapId, kek, Vs1Suite.CredentialKeyLabel);
            WrapAead.OpenWithKek(kek, AccessAad(header), wrapped, opened);
            return new CredentialAccessKey(opened);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(opened);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    /// <summary>Opens the copy sealed under the root key.</summary>
    /// <exception cref="CryptographicException">The blob does not open under this root key and slot.</exception>
    public static CredentialAccessKey OpenWithRootKey(RootKey rootKey, RootSealSlot slot, byte[] sealedKey)
    {
        ArgumentNullException.ThrowIfNull(rootKey);
        var opened = new byte[Size];
        try
        {
            rootKey.OpenBytes(slot, sealedKey, opened);
            return new CredentialAccessKey(opened);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(opened);
            throw;
        }
    }

    /// <summary>Opens the copy sealed to the account's escrow key (<see cref="AccessKeyEscrow"/>).</summary>
    /// <exception cref="CryptographicException">The blob does not open under this root key and slot.</exception>
    public static CredentialAccessKey OpenEscrowed(RootKey rootKey, RootSealSlot slot, byte[] sealedKey)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(sealedKey);
        if (sealedKey.Length != AccessKeyEscrow.SealedSize)
        {
            throw new CryptographicException(WrapAead.Failed);
        }

        var opened = new byte[Size];
        try
        {
            AccessKeyEscrow.Open(rootKey, slot, sealedKey, opened);
            return new CredentialAccessKey(opened);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(opened);
            throw;
        }
    }

    /// <summary>Seals this key to the account's escrow public key, for a webhook made without the root key.</summary>
    public byte[] SealToEscrow(byte[] escrowPublicKey, RootSealSlot slot)
    {
        ArgumentNullException.ThrowIfNull(escrowPublicKey);
        ArgumentNullException.ThrowIfNull(slot);
        return AccessKeyEscrow.Seal(escrowPublicKey, slot, bytes);
    }

    /// <summary>Wraps this key under the credential KEK of <paramref name="secret"/>; the header's wrap id is the credential id.</summary>
    public WrappedKey WrapWithSecret(WrapHeader header, ReadOnlySpan<byte> secret)
    {
        ArgumentNullException.ThrowIfNull(header);
        Span<byte> kek = stackalloc byte[WrapAead.KeySize];
        try
        {
            KekDerivation.FromCredential(secret, header.WrapId, kek, Vs1Suite.CredentialKeyLabel);
            return WrapAead.SealWithKek(kek, salt: null, AccessAad(header), bytes, nonce: null);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    /// <summary>Seals this key under the root key, for rewrapping after a group rotation.</summary>
    public byte[] SealWithRootKey(RootKey rootKey, RootSealSlot slot)
    {
        ArgumentNullException.ThrowIfNull(rootKey);
        return rootKey.SealBytes(slot, bytes);
    }

    /// <summary>Wraps a group's private key for the credential (see <see cref="CredentialWraps"/>).</summary>
    public WrappedKey WrapGroupKey(Key groupKey, WrapHeader header, Guid credentialId, string group, long groupEpoch) =>
        CredentialWraps.WrapGroupKey(groupKey, header, bytes, credentialId, group, groupEpoch);

    /// <summary>Unwraps a group key for one request; dispose it at request end.</summary>
    /// <exception cref="CryptographicException">The wrap does not open under this key, row, group and epoch.</exception>
    public Key UnwrapGroupKey(WrapHeader header, Guid credentialId, string group, long groupEpoch, WrappedKey wrapped, bool exportable = false) =>
        CredentialWraps.UnwrapGroupKey(header, bytes, credentialId, group, groupEpoch, wrapped, exportable);

    public void Dispose() => CryptographicOperations.ZeroMemory(bytes);

    public override string ToString() => nameof(CredentialAccessKey);

    private static byte[] AccessAad(WrapHeader header) =>
        WrapAad.Build(header, WrapAad.CredentialKind, AccessTarget, 0, KdfParameters.HkdfField, string.Empty);
}
