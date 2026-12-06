// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.ReaderGrants;

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>
/// Decides, for each sealed read, whether a browser reader's grant is in force (docs/web-reading.md): the reader is not
/// stopped from the web, the newest manifest the anchor vouches for lists the grant's id with the SHA-256 of its signed
/// bytes, and the grant verifies against that manifest's identity key now. Only the signed grant gives the groups and key
/// epoch; no other column of the row counts. Before anything about the grant is told, the request's MAC must verify under
/// the grant's signing key (<see cref="ReaderAuthKey"/>): without it the grant counts as unknown, so a session cookie alone
/// learns nothing. The session's age and the MAC's time window are the caller's checks.
/// </summary>
public sealed class BrowserReaderAccess(BoundContextFactory contexts, ManifestAnchors anchors, InstanceKeys instance, TimeProvider time)
{
    /// <summary>The last-use time is written at most this often.</summary>
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

    /// <summary>Whether the account's phone holds its keys; every other account gets 404 before any other check.</summary>
    public async Task<bool> IsPhoneAccountAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        return await BrowserReaderRequests.IsPhoneAccountAsync(context, cancellationToken);
    }

    /// <summary>
    /// Whether the read may go on for <paramref name="grantId"/>: <paramref name="mac"/> must be the grant's MAC over
    /// <paramref name="message"/>, the request's <see cref="ReaderAuthKey.Message"/> built from what was sent.
    /// </summary>
    public async Task<BrowserAccess> AuthorizeAsync(Guid userId, Guid grantId, byte[] message, byte[] mac, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        if (!await BrowserReaderRequests.IsPhoneAccountAsync(context, cancellationToken))
        {
            return BrowserAccess.Of(BrowserAccessOutcome.NotPhoneAccount);
        }

        var row = await context.BrowserGrants.AsNoTracking().SingleOrDefaultAsync(g => g.Id == grantId, cancellationToken);
        if (row is null || !Signed(row, message, mac))
        {
            return BrowserAccess.Of(BrowserAccessOutcome.Unknown);
        }

        if (row.StoppedAt is not null)
        {
            return BrowserAccess.Of(BrowserAccessOutcome.NotInForce);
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
        return new BrowserAccess(BrowserAccessOutcome.Granted, new ApiReadAccess(reader, groups), row.Signed, head.Row.Signed, row.CacheOn);
    }

    public override string ToString() => nameof(BrowserReaderAccess);

    private bool Signed(BrowserGrantRow row, byte[] message, byte[] mac)
    {
        var key = ReaderAuthKey.TryOpen(instance.Pepper, row.UserId, row.RequestId, row.SealedAuthKey);
        try
        {
            return key is not null && ReaderAuthKey.Verify(key, message, mac);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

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
