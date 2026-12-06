// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Crypto.ReaderGrants;

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>
/// Decides, for each sealed read, whether a browser reader's grant is in force (docs/web-reading.md): the reader is not
/// stopped from the web, the newest manifest the anchor vouches for lists the grant's id with the SHA-256 of its signed
/// bytes, and the grant verifies against that manifest's identity key now. Only the signed grant gives the groups and key
/// epoch; no other column of the row counts. The session's sign-in age is the caller's check.
/// </summary>
public sealed class BrowserReaderAccess(BoundContextFactory contexts, ManifestAnchors anchors, TimeProvider time)
{
    /// <summary>The last-use time is written at most this often.</summary>
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

    public async Task<BrowserAccess> AuthorizeAsync(Guid userId, Guid grantId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        if (!await BrowserReaderRequests.IsPhoneAccountAsync(context, cancellationToken))
        {
            return BrowserAccess.Of(BrowserAccessOutcome.NotPhoneAccount);
        }

        var row = await context.BrowserGrants.AsNoTracking().SingleOrDefaultAsync(g => g.Id == grantId, cancellationToken);
        if (row is null || row.StoppedAt is not null)
        {
            return BrowserAccess.Of(row is null ? BrowserAccessOutcome.Unknown : BrowserAccessOutcome.NotInForce);
        }

        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        if (!vouched)
        {
            return BrowserAccess.Of(BrowserAccessOutcome.Unavailable);
        }

        var now = time.GetUtcNow();
        var hash = SHA256.HashData(row.Signed);
        if (head is null || !head.Pin.Grants.Any(g => g.GrantId == grantId && g.Hash.AsSpan().SequenceEqual(hash))
            || Verified(row.Signed, userId, head.Pin.IdentityPublicKey, now) is not { } grant || grant.GrantId != grantId)
        {
            return BrowserAccess.Of(BrowserAccessOutcome.NotInForce);
        }

        if (row.LastUsedAt is not { } used || now - used >= TouchInterval)
        {
            await context.BrowserGrants.Where(g => g.Id == grantId).ExecuteUpdateAsync(u => u.SetProperty(g => g.LastUsedAt, now), cancellationToken);
        }

        var reader = new SealedReader(grantId, userId, (int)grant.KeyEpoch, SealedReaderKind.BrowserGrant);
        var groups = grant.Groups.Select(g => TypeGroupNames.Parse(g.Group)).ToList();
        return new BrowserAccess(BrowserAccessOutcome.Granted, new ApiReadAccess(reader, groups), row.Signed, head.Row.Signed);
    }

    public override string ToString() => nameof(BrowserReaderAccess);

    // Group keys of a key epoch beyond an int never reach a reader: SealedKeys carries the key epoch as an int.
    private static BrowserGrant? Verified(byte[] signed, Guid userId, byte[] identity, DateTimeOffset now)
    {
        try
        {
            var grant = BrowserGrantVerifier.Verify(signed, userId, identity, now.ToUnixTimeMilliseconds());
            return grant.KeyEpoch <= int.MaxValue ? grant : null;
        }
        catch (BrowserGrantException)
        {
            return null;
        }
    }
}
