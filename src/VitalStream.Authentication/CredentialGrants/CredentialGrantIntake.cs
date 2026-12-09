// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.ReaderGrants;

namespace VitalStream.Authentication.CredentialGrants;

/// <summary>
/// Takes the phone's re-approval of an API reader or webhook key of a phone-keyed account (docs/phone-keys.md): the change
/// 0 manifest that lists the grant comes first; this checks the grant against that manifest's pin, which the anchor must
/// vouch for (<see cref="CredentialGrantChecks"/>), and in one transaction under the account's row lock replaces the
/// credential's grant and wraps and lifts its pause. A webhook then sends what queued while it was paused, unless the
/// owner paused it. Sending the same approval again is accepted, so the phone may retry.
/// </summary>
public sealed class CredentialGrantIntake(BoundContextFactory contexts, ManifestAnchors anchors, CredentialGuard guard, TimeProvider time)
{
    public async Task<BrowserGrantResult> AcceptAsync(Guid userId, CredentialGrantUpload? upload, CancellationToken cancellationToken)
    {
        if (!CredentialGrantChecks.HasValidShape(upload))
        {
            return BrowserGrantResult.Of(BrowserGrantOutcome.BadRequest);
        }

        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () => await AttemptAsync(userId, upload!, cancellationToken));
    }

    public override string ToString() => nameof(CredentialGrantIntake);

    private async Task<BrowserGrantResult> AttemptAsync(Guid userId, CredentialGrantUpload upload, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await AccountLock.TakeAsync(context, userId, cancellationToken) is null || !await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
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
        var credential = await context.ApiCredentials.SingleOrDefaultAsync(c => c.Id == upload.CredentialId, cancellationToken);
        var webhook = credential?.WebhookId is { } hookId ? await context.Webhooks.SingleOrDefaultAsync(h => h.Id == hookId, cancellationToken) : null;
        var refused = head is null ? "no_manifest" : Refusal(credential, webhook, now)
            ?? (await MakerEndedAsync(context, credential!, webhook, now, cancellationToken) ? "stopped" : null);
        if (refused is not null)
        {
            return BrowserGrantResult.Refused(refused);
        }

        var (grant, reason) = CredentialGrantChecks.Verify(credential!, upload.Grant!, head!.Pin, now.ToUnixTimeMilliseconds());
        reason ??= grant is not null && !WrapsMatch(grant, upload) ? "wraps" : null;
        if (reason is not null)
        {
            return BrowserGrantResult.Refused(reason);
        }

        await StoreAsync(context, credential!, grant!, upload, now, cancellationToken);
        if (webhook is { State: WebhookState.Paused } && !anchors.IsWebhookPaused(userId, webhook.Id))
        {
            (webhook.State, webhook.NextAttemptAt, webhook.ConsecutiveFailures) = (WebhookState.Active, null, 0);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (PostgresErrors.Is(e, PostgresErrors.UniqueViolation))
        {
            return BrowserGrantResult.Refused("id_taken");
        }

        await transaction.CommitAsync(cancellationToken);
        return BrowserGrantResult.Of(BrowserGrantOutcome.Accepted);
    }

    // Only a live reader or webhook key, as this server wrote it, may be re-approved; a webhook stopped meanwhile is over.
    private string? Refusal(ApiCredential? credential, Webhook? webhook, DateTimeOffset now)
    {
        if (credential is null || credential.RevokedAt is not null || credential.ExpiresAt <= now
            || !(CredentialScopes.IsReapprovable(credential.Scopes, credential.PublicKey) || CredentialScopes.IsPhoneWriter(credential.Scopes, credential.PublicKey)))
        {
            return "unknown_credential";
        }

        if (guard.Check(credential) != KeyStanding.Sound)
        {
            return "credential";
        }

        if (credential.WebhookId is not null && (webhook is null || webhook.State == WebhookState.Stopped))
        {
            return "stopped";
        }

        return null;
    }

    // A webhook an agent made and the phone never approved ends with the management key that made it.
    private static async Task<bool> MakerEndedAsync(
        VitalStreamDbContext context, ApiCredential credential, Webhook? webhook, DateTimeOffset now, CancellationToken cancellationToken) =>
        webhook?.CreatedBy is { } maker && credential.PauseReason == CredentialPause.New
        && !await context.ApiCredentials.AnyAsync(c => c.Id == maker && c.RevokedAt == null && c.ExpiresAt > now, cancellationToken);

    // A write grant carries no wraps: a write client is given no group key.
    private static bool WrapsMatch(CredentialGrant grant, CredentialGrantUpload upload) =>
        grant.IsWrite ? upload.Wraps!.Count == 0 : upload.Wraps!.Count == grant.Groups.Count
        && grant.Groups.All(g => upload.Wraps!.Count(w => w.Group == g.Group && w.GroupEpoch == g.GroupEpoch) == 1);

    // The old grant goes with its wraps; the new ones carry the manifest's key epoch, which sealed reads give the client.
    private static async Task StoreAsync(
        VitalStreamDbContext context, ApiCredential credential, CredentialGrant grant, CredentialGrantUpload upload, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await context.CredentialGrants.Where(g => g.CredentialId == credential.Id).ExecuteDeleteAsync(cancellationToken);
        context.CredentialGrants.Add(new CredentialGrantRow
        {
            Id = grant.GrantId, UserId = credential.UserId, CredentialId = credential.Id, Signed = upload.Grant!, KeyEpoch = grant.KeyEpoch,
            ApprovedAt = now, ExpiresAt = DateTimeOffset.FromUnixTimeMilliseconds(grant.ExpiresAtMs),
        });
        context.CredentialGrantWraps.AddRange(upload.Wraps!.Select(w => new CredentialGrantWrap
        {
            Id = w.WrapId, UserId = credential.UserId, GrantId = grant.GrantId, Group = TypeGroupNames.Parse(w.Group!),
            GroupEpoch = w.GroupEpoch, Enc = w.Enc!, Ciphertext = w.Ciphertext!,
        }));
        (credential.PausedAt, credential.PauseReason) = (null, null);
    }
}
