// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Makes webhooks from an unlocked session or through a management key, and gives one a new secret or receiver key. Either way a new
/// <see cref="ApiCredential"/> with <c>hook:</c> scopes is made, whose wraps hold exactly the chosen groups' keys, sealed
/// to the receiver's public key. The server keeps nothing that opens them. The secret only signs; the stored verifier is
/// random, so it authenticates nothing. The hook keeps its id, cursor and log; the former key is revoked in the same
/// transaction, anchored outside Postgres right before the commit. If that commit fails for good, the hook stays stopped
/// and can only be deleted: nothing is left live that the anchor calls revoked.
/// </summary>
public sealed class WebhookIssuer(
    BoundContextFactory contexts,
    InstanceKeys instance,
    CredentialIntegrity credentials,
    CredentialGuard guard,
    WebhookIntegrity webhooks,
    ManifestAnchors anchors,
    IOptions<WebhookOptions> options,
    TimeProvider time)
{
    /// <summary>Makes a webhook, or replaces the key material of <paramref name="existing"/>.</summary>
    public async Task<(WebhookOutcome Outcome, IssuedWebhook? Issued)> IssueAsync(
        Guid userId,
        IWebhookKeySource source,
        WebhookSpec spec,
        Webhook? existing,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(spec);
        if (source.AwaitsPhone && existing is not null)
        {
            return (WebhookOutcome.NoKeys, null);
        }

        if (!options.Value.AllowsPort(new Uri(spec.Url).Port))
        {
            return (WebhookOutcome.PortRefused, null);
        }

        User user;
        await using (var context = contexts.For(userId))
        {
            user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        }

        var credential = NewCredential(user, spec, source, existing);
        var secret = RandomNumberGenerator.GetBytes(WebhookToken.SecretBytes);
        try
        {
            if (source.Wraps(credential, user, spec.Groups) is not { } wraps)
            {
                return (WebhookOutcome.NoKeys, null);
            }

            credential.RowMac = credentials.Tag(credential);
            var webhook = NewWebhook(credential, spec, secret, existing);
            var outcome = await SaveAsync(webhook, existing?.CredentialId, credential, wraps, spec.Groups, cancellationToken);
            return outcome == WebhookOutcome.Done
                ? (outcome, new IssuedWebhook(webhook.Id, WebhookToken.Format(credential.Id, secret), credential.ExpiresAt))
                : (outcome, null);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    private ApiCredential NewCredential(User user, WebhookSpec spec, IWebhookKeySource source, Webhook? existing)
    {
        // Whole milliseconds, as the database and the tag keep it.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds());
        return new ApiCredential
        {
            Id = source.CredentialId,
            IssuedBy = source.IssuedBy,
            PublicKeyFrom = existing is null ? source.IssuedBy : spec.PublicKeyFrom,
            UserId = user.Id,
            Name = spec.Name,
            PublicKey = spec.PublicKey,
            WebhookId = existing?.Id ?? Guid.NewGuid(),
            Scopes = [.. spec.Groups.Select(g => CredentialScopes.HookPrefix + TypeGroupNames.NameOf(g)).Order(StringComparer.Ordinal)],
            KeyEpoch = user.KeyEpoch,
            CreatedAt = now,
            ExpiresAt = spec.LifetimeDays is { } days ? now.AddDays(days) : WebhookPolicy.NoExpiry,
            Verifier = RandomNumberGenerator.GetBytes(CredentialWraps.VerifierSize),
            PausedAt = source.AwaitsPhone ? now : null,
            PauseReason = source.AwaitsPhone ? CredentialPause.New : null,
        };
    }

    private Webhook NewWebhook(ApiCredential credential, WebhookSpec spec, byte[] secret, Webhook? existing)
    {
        var signing = WebhookSigningKey.Derive(secret, credential.Id);
        try
        {
            var webhook = new Webhook
            {
                Id = credential.WebhookId!.Value,
                UserId = credential.UserId,
                CredentialId = credential.Id,
                Url = spec.Url,
                SealedSigningKey = WebhookSigningKey.Seal(instance.Pepper, credential.UserId, credential.Id, signing),
                StartSeq = existing?.StartSeq ?? 0,
                ContextSkippedThrough = existing?.ContextSkippedThrough ?? 0,
                CreatedAt = existing?.CreatedAt ?? credential.CreatedAt,
                CaughtUpAt = credential.CreatedAt,
                CreatedBy = existing is null ? credential.IssuedBy : existing.CreatedBy,
            };

            // A new secret keeps the row's choice; only a new hook takes the spec's.
            WebhookLocationEvents.Apply(webhook, spec.LocationEvents, spec.CollectMinutes, newest: 0);

            webhook.RowMac = webhooks.Tag(webhook);
            return webhook;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(signing);
        }
    }

    // Takes the account lock, as a group rotation does, so a rotation is either seen here or sees this hook. Repeat-safe:
    // a repeat after a lost commit reply finds the credential by its id.
    private async Task<WebhookOutcome> SaveAsync(
        Webhook webhook, Guid? replaced, ApiCredential credential, List<KeyWrap> wraps, IReadOnlyList<TypeGroup> groups, CancellationToken cancellationToken)
    {
        // Whether an earlier attempt of this call anchored the revocation; a repeat must not take it for another's.
        var anchored = false;
        await using var outer = contexts.For(credential.UserId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(credential.UserId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var awaitsPhone = credential.PauseReason == CredentialPause.New;
            var epoch = awaitsPhone
                ? await PhoneKeyedEpochAsync(context, credential.UserId, cancellationToken)
                : await AccountLock.TakeForServerKeysAsync(context, credential.UserId, cancellationToken);
            if (epoch != credential.KeyEpoch || !guard.IsAnchorReadable)
            {
                return WebhookOutcome.KeysChanged;
            }

            // Ours from an attempt whose reply was lost; an agent may also have named an id that is taken, by anyone.
            if (await TakenAsync(context, credential, wraps, cancellationToken) is { } taken)
            {
                return taken;
            }

            if (credential.IssuedBy is { } manager && !await IsLiveAsync(context, credential.UserId, manager, cancellationToken))
            {
                return WebhookOutcome.NoKeys;
            }

            if (!await WebhookBudget.TryIssueAsync(context, credential.UserId, replaced is null ? null : webhook.Id, time.GetUtcNow(), cancellationToken))
            {
                return WebhookOutcome.TooOften;
            }

            if (!awaitsPhone && !await CredentialIssuer.CoversAsync(context, wraps, groups, cancellationToken))
            {
                return WebhookOutcome.KeysChanged;
            }

            context.ApiCredentials.Add(CredentialIssuer.Copy(credential));
            context.KeyWraps.AddRange(wraps.Select(CredentialIssuer.Copy));
            context.Notices.Add(NoticeRows.New(credential.UserId, NoticeKind.WebhookCreated, time.GetUtcNow(), credentialId: credential.Id));
            var outcome = await PutAsync(context, webhook, credential, replaced, cancellationToken);
            if (outcome == WebhookOutcome.Done && replaced is { } old)
            {
                outcome = await RetireAsync(context, webhook.UserId, old, anchored, credential is { IssuedBy: null, PublicKeyFrom: null }, cancellationToken);
            }

            if (outcome != WebhookOutcome.Done)
            {
                return outcome;
            }

            await context.SaveChangesAsync(cancellationToken);

            // From here on the caller's cancellation is ignored, so the anchor and the database do not part.
            if (replaced is { } retired && !anchored)
            {
                anchors.RevokeCredential(webhook.UserId, retired, WebhookPolicy.NoExpiry, time.GetUtcNow());
                anchored = true;
            }

            await transaction.CommitAsync(CancellationToken.None);
            return outcome;
        });
    }

    private static async Task<WebhookOutcome?> TakenAsync(VitalStreamDbContext context, ApiCredential credential, List<KeyWrap> wraps, CancellationToken cancellationToken)
    {
        var stored = await context.ApiCredentials.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Id == credential.Id).Select(c => c.Verifier).SingleOrDefaultAsync(cancellationToken);
        if (stored is not null)
        {
            // The verifier is random per call, so only our own row has it.
            return stored.AsSpan().SequenceEqual(credential.Verifier) ? WebhookOutcome.Done : WebhookOutcome.KeysChanged;
        }

        var ids = wraps.Select(w => w.Id).ToList();
        return await context.KeyWraps.IgnoreQueryFilters().AnyAsync(w => ids.Contains(w.Id), cancellationToken) ? WebhookOutcome.KeysChanged : null;
    }

    // Under the account lock: a management key revoked meanwhile makes nothing more.
    private async Task<bool> IsLiveAsync(VitalStreamDbContext context, Guid userId, Guid managementKeyId, CancellationToken cancellationToken)
    {
        var manager = await context.ApiCredentials.AsNoTracking().SingleOrDefaultAsync(c => c.Id == managementKeyId, cancellationToken);
        return manager is not null && guard.IsSound(manager) && manager.ExpiresAt > time.GetUtcNow();
    }

    // Takes the replaced key material away. Refused when it was revoked meanwhile (a deletion as leaked, say) or is not
    // authentic: a new secret must not bring such a hook back.
    private async Task<WebhookOutcome> RetireAsync(VitalStreamDbContext context, Guid userId, Guid replaced, bool anchored, bool ownersKey, CancellationToken cancellationToken)
    {
        var old = await context.ApiCredentials.SingleAsync(c => c.Id == replaced, cancellationToken);
        var standing = guard.Check(old, retiring: anchored);
        if (standing != KeyStanding.Sound && !(standing == KeyStanding.Leaked && ownersKey))
        {
            return WebhookOutcome.Tampered;
        }

        var now = time.GetUtcNow();
        await context.KeyWraps.Where(w => w.CredentialId == replaced).ExecuteDeleteAsync(cancellationToken);
        old.RevokedAt = now;
        old.RowMac = credentials.Tag(old);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.WebhookRevoked, now, credentialId: replaced));
        return WebhookOutcome.Done;
    }

    // The account lock, for a hook that waits for the phone: only while the account is still phone-keyed.
    private static async Task<int?> PhoneKeyedEpochAsync(VitalStreamDbContext context, Guid userId, CancellationToken cancellationToken) =>
        await AccountLock.TakeAsync(context, userId, cancellationToken) is { } epoch && await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken)
            ? epoch
            : null;

    private async Task<WebhookOutcome> PutAsync(
        VitalStreamDbContext context, Webhook webhook, ApiCredential credential, Guid? replaced, CancellationToken cancellationToken)
    {
        if (replaced is null)
        {
            if (await context.Webhooks.CountAsync(cancellationToken) >= WebhookPolicy.MaxPerAccount)
            {
                return WebhookOutcome.TooMany;
            }

            // Only what changes from now on is delivered; the tag covers where that is.
            webhook.StartSeq = await SampleQueries.NewestChangeAsync(context, cancellationToken);
            context.Webhooks.Add(new Webhook
            {
                Id = webhook.Id, UserId = webhook.UserId, CredentialId = webhook.CredentialId, Url = webhook.Url,
                SealedSigningKey = webhook.SealedSigningKey, CreatedAt = webhook.CreatedAt, RowMac = webhooks.Tag(webhook),
                CreatedBy = webhook.CreatedBy, StartSeq = webhook.StartSeq, Cursor = webhook.StartSeq, CaughtUpAt = webhook.CaughtUpAt,
                VisitsAfter = webhook.VisitsAfter, MovesAfter = webhook.MovesAfter, TracksAfter = webhook.TracksAfter,
                WorkoutsAfter = webhook.WorkoutsAfter,
                CollectMinutes = webhook.CollectMinutes,
                State = credential.PauseReason == CredentialPause.New ? WebhookState.Paused : WebhookState.Active,
            });
            return WebhookOutcome.Done;
        }

        // Another new secret, or a deletion, may have come first. The row is locked and tagged again as it is now, so a
        // context marker a delivery moved meanwhile is kept; a row that is not authentic is not given a new tag.
        var row = await context.Webhooks.FromSql($"SELECT * FROM webhooks WHERE id = {webhook.Id} AND credential_id = {replaced} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return WebhookOutcome.NotFound;
        }

        if (!webhooks.Verify(row))
        {
            return WebhookOutcome.Tampered;
        }

        (row.CredentialId, row.Url, row.SealedSigningKey) = (webhook.CredentialId, webhook.Url, webhook.SealedSigningKey);
        row.RowMac = webhooks.Tag(row);
        row.State = row.State == WebhookState.Stopped ? WebhookState.Active : row.State;
        return WebhookOutcome.Done;
    }
}
