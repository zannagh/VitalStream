// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Credentials;

/// <summary>The stored forms of a credential's key material, shared by creation, rotation and requests.</summary>
public static class CredentialKeyRows
{
    /// <summary>A <c>key_wraps</c> row holding one group key epoch for the credential, wrapped under its access key.</summary>
    public static KeyWrap GroupWrap(CredentialAccessKey access, ApiCredential credential, TypeGroup group, int groupEpoch, Key groupKey)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(credential);
        var id = Guid.NewGuid();
        var header = new WrapHeader(credential.UserId, id, credential.KeyEpoch);
        var wrapped = access.WrapGroupKey(groupKey, header, credential.Id, TypeGroupNames.NameOf(group), groupEpoch);
        return new KeyWrap
        {
            Id = id,
            UserId = credential.UserId,
            Kind = KeyWrapKind.Credential,
            Group = group,
            GroupEpoch = groupEpoch,
            CredentialId = credential.Id,
            KeyEpoch = credential.KeyEpoch,
            Kdf = KdfPolicy.RecoveryJson,
            Nonce = wrapped.Nonce,
            Ciphertext = wrapped.Ciphertext,
        };
    }

    /// <summary>Opens a group wrap of the credential; throws <see cref="System.Security.Cryptography.CryptographicException"/> if it does not open.</summary>
    /// <remarks>Only a management key's wraps are opened <paramref name="exportable"/>, to wrap them again for a webhook.</remarks>
    public static Key OpenGroupWrap(CredentialAccessKey access, KeyWrap wrap, bool exportable = false)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(wrap);
        var header = new WrapHeader(wrap.UserId, wrap.Id, wrap.KeyEpoch);
        return access.UnwrapGroupKey(header, wrap.CredentialId!.Value, TypeGroupNames.NameOf(wrap.Group!.Value), wrap.GroupEpoch!.Value, new WrappedKey(null, wrap.Nonce, wrap.Ciphertext), exportable);
    }

    public static WrapHeader AccessHeader(ApiCredential credential) => new(credential.UserId, credential.Id, credential.KeyEpoch);

    public static RootSealSlot AccessSlot(ApiCredential credential) => RootSealSlot.Credential(credential.UserId, credential.KeyEpoch, credential.Id);
}
