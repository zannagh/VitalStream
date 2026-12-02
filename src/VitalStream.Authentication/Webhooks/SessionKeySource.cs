// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Webhooks;

/// <summary>The group keys of the owner's unlocked session.</summary>
public sealed class SessionKeySource(KeyVault vault, Guid sessionId) : IWebhookKeySource
{
    public Guid? IssuedBy => null;

    public List<KeyWrap>? Prepare(ApiCredential credential, byte[] secret, User user, IReadOnlyList<TypeGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(user);
        return vault.TryUse(sessionId, user.Id, keys => keys.AreCurrentFor(user) ? Fill(credential, secret, keys, groups) : null, out var wraps)
            ? wraps
            : null;
    }

    // Runs under the vault entry's lock.
    private static List<KeyWrap> Fill(ApiCredential credential, byte[] secret, UnlockedKeys keys, IReadOnlyList<TypeGroup> groups)
    {
        using var access = CredentialAccessKey.Create();
        var accessWrap = access.WrapWithSecret(CredentialKeyRows.AccessHeader(credential), secret);
        credential.AccessWrapNonce = accessWrap.Nonce;
        credential.AccessWrapCiphertext = accessWrap.Ciphertext;
        credential.SealedAccessKey = access.SealWithRootKey(keys.RootKey, CredentialKeyRows.AccessSlot(credential));
        return [.. keys.AllGroupKeys
            .Where(entry => groups.Contains(entry.Key.Group))
            .Select(entry => CredentialKeyRows.GroupWrap(access, credential, entry.Key.Group, entry.Key.Epoch, entry.Value))];
    }
}
