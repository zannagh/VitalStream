// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Crypto.ReaderGrants;

namespace VitalStream.Authentication.CredentialGrants;

/// <summary>
/// The grant an API reader or webhook key of a phone-keyed account reads under now, checked as the intake checks it: the
/// credential is not paused; the newest manifest the anchor vouches for lists the grant; the grant verifies against it
/// (so it has not expired), names this credential and its receiver key, and its key epoch and group epochs are that
/// manifest's. Only this makes the <see cref="SealedReaderKind.CredentialGrant"/> reader that the grant's wraps are served
/// to, so every read and every delivery, manual ones too, passes this check. A read never takes a write grant, and the
/// write intake (<see cref="WriteGrantAsync"/>) never takes a read grant.
/// </summary>
public sealed class CredentialGrantAccess(ManifestAnchors anchors, TimeProvider time)
{
    /// <summary>The granted groups; empty when no grant is in force.</summary>
    public async Task<IReadOnlyList<TypeGroup>> GroupsAsync(
        VitalStreamDbContext context, ApiCredential credential, CancellationToken cancellationToken) =>
        (await InForceAsync(context, credential, cancellationToken))?.Groups ?? [];

    /// <summary>The reader of the grant in force and its groups; null when there is none.</summary>
    public async Task<CredentialGrantInForce?> InForceAsync(
        VitalStreamDbContext context, ApiCredential credential, CancellationToken cancellationToken)
    {
        if (await CheckedAsync(context, credential, write: false, cancellationToken) is not { } grant)
        {
            return null;
        }

        var groups = CredentialGrantChecks.Groups(credential, grant);
        var reader = SealedReader.CheckedCredentialGrant(credential.Id, credential.UserId, (int)grant.KeyEpoch, grant.GrantId);
        return new CredentialGrantInForce(reader, groups);
    }

    /// <summary>The write grant a write client writes under now, checked the same way; null when there is none.</summary>
    public Task<CredentialGrant?> WriteGrantAsync(VitalStreamDbContext context, ApiCredential credential, CancellationToken cancellationToken) =>
        CheckedAsync(context, credential, write: true, cancellationToken);

    private async Task<CredentialGrant?> CheckedAsync(
        VitalStreamDbContext context, ApiCredential credential, bool write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(credential);
        if (credential.PublicKey is null || credential.PausedAt is not null)
        {
            return null;
        }

        var row = await context.CredentialGrants.AsNoTracking().SingleOrDefaultAsync(g => g.CredentialId == credential.Id, cancellationToken);
        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = row is null ? (false, null) : await PhoneManifestHeads.ReadAsync(context, anchors, credential.UserId, storedPin, cancellationToken);
        var hash = row is null ? [] : SHA256.HashData(row.Signed);
        if (!vouched || head is null || !head.Pin.Grants.Any(g => g.GrantId == row!.Id && g.Hash.AsSpan().SequenceEqual(hash)))
        {
            return null;
        }

        return Verified(row!, credential, head.Pin) is { } grant && grant.IsWrite == write ? grant : null;
    }

    private CredentialGrant? Verified(CredentialGrantRow row, ApiCredential credential, PhoneManifestPin pin)
    {
        try
        {
            var grant = CredentialGrantVerifier.Verify(row.Signed, credential.UserId, pin.IdentityPublicKey, time.GetUtcNow().ToUnixTimeMilliseconds());
            return grant.CredentialId == credential.Id && grant.GrantId == row.Id && grant.KeyEpoch == row.KeyEpoch
                && grant.KeyEpoch == pin.KeyEpoch && grant.KeyEpoch <= int.MaxValue
                && grant.Groups.All(g => pin.Listed.Any(l => l.Group == g.Group && l.GroupEpoch == g.GroupEpoch))
                && grant.ReceiverPublicKey.AsSpan().SequenceEqual(credential.PublicKey)
                ? grant
                : null;
        }
        catch (BrowserGrantException)
        {
            return null;
        }
    }
}
