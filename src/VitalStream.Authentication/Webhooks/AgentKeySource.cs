// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Wraps an agent sealed itself with its management key's group keys. The server can open neither, so it checks what it
/// can: the groups are ones the key may hand out, the sizes are right, and saving requires every stored epoch exactly
/// once. A wrong wrap only fails at its own receiver. An agent cannot seal a key it was never given.
/// </summary>
public sealed class AgentKeySource(ApiCredential manager, Guid credentialId, IReadOnlyList<AgentWrap> wraps) : IWebhookKeySource
{
    public const int MaxWraps = 512;

    public Guid? IssuedBy => manager.Id;

    public Guid CredentialId => credentialId;

    public List<KeyWrap>? Wraps(ApiCredential credential, User user, IReadOnlyList<TypeGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentNullException.ThrowIfNull(user);
        if (manager.KeyEpoch != user.KeyEpoch || groups.Except(CredentialScopes.GrantGroups(manager.Scopes)).Any())
        {
            return null;
        }

        var rows = new List<KeyWrap>();
        foreach (var wrap in wraps)
        {
            if (!TypeGroupNames.TryParse(wrap.Group, out var group) || !groups.Contains(group) || wrap.WrapId == Guid.Empty
                || wrap.Enc?.Length != ReceiverWraps.EncapsulatedKeySize || wrap.Ciphertext?.Length != ReceiverWraps.CiphertextSize)
            {
                return null;
            }

            rows.Add(new KeyWrap
            {
                Id = wrap.WrapId, UserId = credential.UserId, Kind = KeyWrapKind.Credential, Group = group, GroupEpoch = wrap.GroupEpoch,
                CredentialId = credential.Id, KeyEpoch = credential.KeyEpoch, Kdf = "{}", Nonce = wrap.Enc, Ciphertext = wrap.Ciphertext,
            });
        }

        var distinct = rows.DistinctBy(r => r.Id).Count() == rows.Count && rows.DistinctBy(r => (r.Group, r.GroupEpoch)).Count() == rows.Count;
        return distinct ? rows : null;
    }
}
