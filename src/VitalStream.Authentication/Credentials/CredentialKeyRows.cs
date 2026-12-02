// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Credentials;

/// <summary>The stored forms of a credential's key material, shared by creation, rotation and requests.</summary>
public static class CredentialKeyRows
{
    /// <summary>A <c>key_wraps</c> row holding one group key epoch, sealed to the receiver's public key; its nonce column holds the HPKE encapsulated key.</summary>
    public static KeyWrap ReceiverWrap(ApiCredential credential, TypeGroup group, int groupEpoch, Key groupKey)
    {
        ArgumentNullException.ThrowIfNull(credential);
        var id = Guid.NewGuid();
        var header = new WrapHeader(credential.UserId, id, credential.KeyEpoch);
        var wrapped = ReceiverWraps.Seal(groupKey, credential.PublicKey!, header, credential.Id, TypeGroupNames.NameOf(group), groupEpoch);
        return new KeyWrap
        {
            Id = id,
            UserId = credential.UserId,
            Kind = KeyWrapKind.Credential,
            Group = group,
            GroupEpoch = groupEpoch,
            CredentialId = credential.Id,
            KeyEpoch = credential.KeyEpoch,
            Kdf = "{}",
            Nonce = wrapped.EncapsulatedKey,
            Ciphertext = wrapped.Ciphertext,
        };
    }
}
