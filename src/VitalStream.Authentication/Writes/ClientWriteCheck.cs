// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.CredentialGrants;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Writes;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// What a write on an account whose phone holds the keys must bring (docs/phone-keys.md): it comes from a write client
/// the phone approved, under a write grant in force (listed in the newest manifest the anchor vouches for) that covers the
/// type's group, and carries the client's own signature over exactly this write, made within five minutes of the server's
/// clock. The phone checks the same again before it applies it; this keeps what it would refuse out of its queue.
/// </summary>
public sealed class ClientWriteCheck(CredentialGrantAccess grants, TimeProvider time)
{
    /// <summary>The refusal, or null; call under the account lock. <paramref name="type"/> is null for a deletion.</summary>
    public async Task<WriteOutcome?> RefusalAsync(
        VitalStreamDbContext context, ApiCredential credential, ClientSigned? signed, string? type, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credential);
        if (signed is null)
        {
            return WriteOutcome.Unsigned;
        }

        if (!CredentialScopes.IsPhoneWriter(credential.Scopes, credential.PublicKey))
        {
            return WriteOutcome.Forbidden;
        }

        if (await grants.WriteGrantAsync(context, credential, cancellationToken) is not { } grant
            || (type is not null && !grant.Groups.Any(g => CredentialScopes.GroupTypes(g.Group).Contains(type, StringComparer.Ordinal))))
        {
            return WriteOutcome.NotApproved;
        }

        return ClientWriteSignature.IsValid(credential.PublicKey!, signed.Message, signed.SignedAtMs, signed.Signature, time.GetUtcNow())
            ? null
            : WriteOutcome.BadSignature;
    }

    public override string ToString() => nameof(ClientWriteCheck);
}
