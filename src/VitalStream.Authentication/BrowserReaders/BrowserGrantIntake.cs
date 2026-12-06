// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.ReaderGrants;

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>
/// Takes the grant a phone signed for a browser's request (docs/web-reading.md). The phone first sends the change 0
/// manifest that lists the grant; this then checks the grant against that manifest's pin, which the anchor must vouch for
/// (<see cref="BrowserGrantChecks"/>), and stores the grant, its wraps and the answer to the request in one transaction
/// under the account's row lock. Sending the same grant again for the same request is accepted, so the phone may retry.
/// </summary>
public sealed class BrowserGrantIntake(BoundContextFactory contexts, ManifestAnchors anchors, TimeProvider time)
{
    public async Task<BrowserGrantResult> AcceptAsync(Guid userId, BrowserGrantUpload? upload, CancellationToken cancellationToken)
    {
        if (!BrowserGrantChecks.HasValidShape(upload))
        {
            return BrowserGrantResult.Of(BrowserGrantOutcome.BadRequest);
        }

        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () => await AttemptAsync(userId, upload!, cancellationToken));
    }

    public override string ToString() => nameof(BrowserGrantIntake);

    private async Task<BrowserGrantResult> AttemptAsync(Guid userId, BrowserGrantUpload upload, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await AccountLock.TakeAsync(context, userId, cancellationToken) is null || !await BrowserReaderRequests.IsPhoneAccountAsync(context, cancellationToken))
        {
            return BrowserGrantResult.Of(BrowserGrantOutcome.NotPhoneAccount);
        }

        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        if (!vouched)
        {
            return BrowserGrantResult.Of(BrowserGrantOutcome.Unavailable);
        }

        var request = await context.BrowserReaderRequests.SingleOrDefaultAsync(r => r.Id == upload.RequestId, cancellationToken);
        var now = time.GetUtcNow();
        if (request?.GrantId is { } answered)
        {
            return await RepeatAsync(context, request, answered, upload, cancellationToken);
        }

        if (head is null || !BrowserGrantChecks.AnswersRequest(request, upload.Secret!, now))
        {
            return BrowserGrantResult.Refused(head is null ? "no_manifest" : "unknown_request");
        }

        var (grant, reason) = BrowserGrantChecks.Verify(userId, upload.Grant!, request!, head.Pin, now.ToUnixTimeMilliseconds());
        reason ??= grant is not null && !BrowserGrantChecks.WrapsMatch(grant, upload.Wraps!) ? "wraps" : null;
        reason ??= await CapacityReasonAsync(context, grant!.GrantId, [.. upload.Wraps!.Select(w => w.WrapId)], cancellationToken);
        if (reason is not null)
        {
            return BrowserGrantResult.Refused(reason);
        }

        Store(context, userId, request!, grant!, upload, now);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return BrowserGrantResult.Of(BrowserGrantOutcome.Accepted);
    }

    // The request was answered before: the same grant again (with the secret) is accepted, anything else is not.
    private static async Task<BrowserGrantResult> RepeatAsync(
        VitalStreamDbContext context, BrowserReaderRequest request, Guid answered, BrowserGrantUpload upload, CancellationToken cancellationToken)
    {
        var stored = await context.BrowserGrants.Where(g => g.Id == answered).Select(g => g.Signed).SingleOrDefaultAsync(cancellationToken);
        var same = stored is not null && CryptographicOperations.FixedTimeEquals(SHA256.HashData(upload.Secret!), request.SecretHash)
            && stored.AsSpan().SequenceEqual(upload.Grant);
        return same ? BrowserGrantResult.Of(BrowserGrantOutcome.Accepted) : BrowserGrantResult.Refused("answered");
    }

    // Grant and wrap ids are unique across accounts, so the lookup ignores the account filter; it only answers whether one is taken.
    private static async Task<string?> CapacityReasonAsync(VitalStreamDbContext context, Guid grantId, List<Guid> wrapIds, CancellationToken cancellationToken)
    {
        if (await context.BrowserGrants.IgnoreQueryFilters().AnyAsync(g => g.Id == grantId, cancellationToken)
            || await context.BrowserGrantWraps.IgnoreQueryFilters().AnyAsync(w => wrapIds.Contains(w.Id), cancellationToken))
        {
            return "id_taken";
        }

        return await context.BrowserGrants.CountAsync(cancellationToken) >= BrowserReaderPolicy.MaxGrants ? "too_many" : null;
    }

    private static void Store(
        VitalStreamDbContext context, Guid userId, BrowserReaderRequest request, BrowserGrant grant, BrowserGrantUpload upload, DateTimeOffset now)
    {
        context.BrowserGrants.Add(new BrowserGrantRow
        {
            Id = grant.GrantId, UserId = userId, RequestId = request.Id, Signed = upload.Grant!,
            Groups = [.. grant.Groups.Select(g => g.Group)], CreatedAt = now,
            ExpiresAt = DateTimeOffset.FromUnixTimeMilliseconds(grant.ExpiresAtMs),
        });
        context.BrowserGrantWraps.AddRange(upload.Wraps!.Select(w => new BrowserGrantWrap
        {
            Id = w.WrapId, UserId = userId, GrantId = grant.GrantId, Group = TypeGroupNames.Parse(w.Group!),
            GroupEpoch = w.GroupEpoch, Enc = w.Enc!, Ciphertext = w.Ciphertext!,
        }));
        request.GrantId = grant.GrantId;
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.BrowserReaderAdded, now));
    }
}
