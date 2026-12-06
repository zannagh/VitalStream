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

        var now = time.GetUtcNow();
        if (head is not null)
        {
            await BrowserGrantSweep.RunAsync(context, head.Pin, cancellationToken);
        }

        var request = await context.BrowserReaderRequests.SingleOrDefaultAsync(r => r.Id == upload.RequestId, cancellationToken);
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
        reason ??= await BrowserGrantSweep.LiveCountAsync(context, now, cancellationToken) >= BrowserReaderPolicy.MaxGrants ? "too_many" : null;
        if (reason is not null)
        {
            return BrowserGrantResult.Refused(reason);
        }

        Store(context, userId, request!, grant!, upload, now);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (PostgresErrors.Is(e, PostgresErrors.UniqueViolation))
        {
            // A grant or wrap id that another row, of any account, already has.
            return BrowserGrantResult.Refused("id_taken");
        }

        await transaction.CommitAsync(cancellationToken);
        return BrowserGrantResult.Of(BrowserGrantOutcome.Accepted);
    }

    // The request was answered before: the same grant again (with the secret) is accepted while the reader is live; a reader
    // stopped from the web (or swept) cannot come back this way, and anything else is not the answer.
    private static async Task<BrowserGrantResult> RepeatAsync(
        VitalStreamDbContext context, BrowserReaderRequest request, Guid answered, BrowserGrantUpload upload, CancellationToken cancellationToken)
    {
        var stored = await context.BrowserGrants.Where(g => g.Id == answered).Select(g => new { g.Signed, g.StoppedAt }).SingleOrDefaultAsync(cancellationToken);
        var same = CryptographicOperations.FixedTimeEquals(SHA256.HashData(upload.Secret!), request.SecretHash)
            && (stored is null || stored.Signed.AsSpan().SequenceEqual(upload.Grant));
        return !same ? BrowserGrantResult.Refused("answered")
            : stored is null || stored.StoppedAt is not null ? BrowserGrantResult.Refused("stopped")
            : BrowserGrantResult.Of(BrowserGrantOutcome.Accepted);
    }

    private static void Store(
        VitalStreamDbContext context, Guid userId, BrowserReaderRequest request, BrowserGrant grant, BrowserGrantUpload upload, DateTimeOffset now)
    {
        context.BrowserGrants.Add(new BrowserGrantRow
        {
            Id = grant.GrantId, UserId = userId, RequestId = request.Id, Signed = upload.Grant!, SealedAuthKey = request.SealedAuthKey,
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
