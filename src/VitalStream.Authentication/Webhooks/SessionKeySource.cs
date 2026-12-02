// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>Seals the group keys of the owner's unlocked session to the receiver.</summary>
public sealed class SessionKeySource(KeyVault vault, Guid sessionId) : IWebhookKeySource
{
    public Guid? IssuedBy => null;

    public Guid CredentialId { get; } = Guid.NewGuid();

    public List<KeyWrap>? Wraps(ApiCredential credential, User user, IReadOnlyList<TypeGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(user);
        return vault.TryUse(sessionId, user.Id, keys => keys.AreCurrentFor(user) ? Seal(credential, keys, groups) : null, out var wraps) ? wraps : null;
    }

    // Every epoch of the chosen groups' keys. Runs under the vault entry's lock.
    private static List<KeyWrap> Seal(ApiCredential credential, UnlockedKeys keys, IReadOnlyList<TypeGroup> groups) =>
        [.. keys.AllGroupKeys
            .Where(entry => groups.Contains(entry.Key.Group))
            .Select(entry => CredentialKeyRows.ReceiverWrap(credential, entry.Key.Group, entry.Key.Epoch, entry.Value))];
}
