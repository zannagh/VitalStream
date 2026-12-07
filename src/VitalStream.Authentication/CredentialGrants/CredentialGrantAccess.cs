// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.ReaderGrants;

namespace VitalStream.Authentication.CredentialGrants;

/// <summary>
/// Which groups an API reader or webhook key of a phone-keyed account reads now: those of its grant, while the credential is
/// not paused, the newest manifest the anchor vouches for lists the grant, and the grant verifies against it and names this
/// credential and its receiver key. Checked on every read and every delivery, as for browser readers.
/// </summary>
public sealed class CredentialGrantAccess(ManifestAnchors anchors, TimeProvider time)
{
    /// <summary>The granted groups; empty when no grant is in force.</summary>
    public async Task<IReadOnlyList<TypeGroup>> GroupsAsync(
        VitalStreamDbContext context, ApiCredential credential, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(credential);
        if (credential.PublicKey is null || credential.PausedAt is not null)
        {
            return [];
        }

        var row = await context.CredentialGrants.AsNoTracking().SingleOrDefaultAsync(g => g.CredentialId == credential.Id, cancellationToken);
        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = row is null ? (false, null) : await PhoneManifestHeads.ReadAsync(context, anchors, credential.UserId, storedPin, cancellationToken);
        if (!vouched || head is null)
        {
            return [];
        }

        var hash = SHA256.HashData(row!.Signed);
        if (!head.Pin.Grants.Any(g => g.GrantId == row.Id && g.Hash.AsSpan().SequenceEqual(hash)))
        {
            return [];
        }

        try
        {
            var grant = CredentialGrantVerifier.Verify(row.Signed, credential.UserId, head.Pin.IdentityPublicKey, time.GetUtcNow().ToUnixTimeMilliseconds());
            return grant.CredentialId == credential.Id && grant.KeyEpoch == row.KeyEpoch
                && grant.ReceiverPublicKey.AsSpan().SequenceEqual(credential.PublicKey)
                ? CredentialGrantChecks.Groups(credential, grant)
                : [];
        }
        catch (BrowserGrantException)
        {
            return [];
        }
    }
}
