// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Carries out due resets, every <see cref="Interval"/>: one account per transaction, each bulk statement bound to that
/// account. The account keeps its sign-in, sessions, passkeys, devices and notices; everything encrypted and everything
/// derived from it goes: samples (tombstones included), data keys, upload results, queued writes, pending deletes, API
/// credentials, key wraps, group keys, the identity key, the manifest and pairing codes; for an account whose phone holds
/// the keys also its phone-signed manifests, its pin and its browser readers (the anchor forgets the phone chain once the
/// transaction committed, see <see cref="ManifestAnchors.FinishReset"/>). Its sessions are locked and its
/// devices are marked to need their owner's confirmation before they upload again (<see cref="DeviceUploads"/>). Setup
/// then makes new keys in the next key epoch, whose manifest carries no cross-signature, so phones stop and ask their
/// owner before uploading again. Because nothing of the old samples or upload results is kept, the phone may upload the
/// same sample UUIDs and batch ids again. With phone setup on, a ready account whose phone holds the keys goes back to
/// awaiting its phone instead (as one with a phone paired but not finished always does): its phones are unpaired and
/// their grants withdrawn, the anchor keeps (or records anew) its opt-in, and the next setup QR starts a new genesis.
/// </summary>
public sealed partial class ResetWorker(
    IServiceScopeFactory scopes,
    KeyVault vault,
    ManifestAnchors anchors,
    DeviceGrants deviceGrants,
    HeldUnpairings unpairings,
    WriteGrants grants,
    IOptions<PhoneSetupOptions> phoneSetup,
    TimeProvider time,
    ILogger<ResetWorker> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Accounts.ResetWorker";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    // Whether the account, its row as the reset left it, waits for its phone: its opt-in stays in the anchor.
    private static readonly Expression<Func<User, bool>> AwaitsPhone =
        u => u.KeyAuthority == KeyAuthority.Phone && u.AccountState == AccountState.AwaitingPhone;

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var contexts = scope.ServiceProvider.GetRequiredService<BoundContextFactory>();
        var now = time.GetUtcNow();
        List<Guid> due;
        await using (var context = contexts.For(null))
        {
            await ReconcileAsync(context, now, cancellationToken);
            due = await context.Users.IgnoreQueryFilters()
                .Where(u => u.ResetDueAt != null && u.ResetDueAt <= now)
                .Select(u => u.Id)
                .ToListAsync(cancellationToken);
        }

        // Locked whatever the wipe reports: also after an attempt whose commit reply was lost, the keys are gone.
        foreach (var userId in due)
        {
            vault.LockUser(userId);
            await WipeAsync(contexts, userId, now, cancellationToken);
            vault.LockUser(userId);
        }

        // Whatever any path left behind: held-back unpairings whose account has no reset in the anchor are completed.
        await unpairings.SettleAsync(contexts, now, cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(Interval, time, stoppingToken);
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }
        }
    }

    // The claim clears the due time with the keys, so a cancelled reset is skipped and a repeat after a lost commit
    // reply finds nothing due.
    private async Task<bool> WipeAsync(BoundContextFactory contexts, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var setupOn = phoneSetup.Value.Enabled;
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var claimed = await ClaimAsync(context, now, setupOn, cancellationToken);
            if (claimed == 0)
            {
                // Also a repeat whose earlier attempt committed but lost its reply: finish what that attempt marked.
                await unpairings.FinishMarkedAsync(context, userId, cancellationToken);
                return false;
            }

            // The delay must have run from a request this server recorded outside Postgres; otherwise roll the claim back.
            if (!anchors.IsResetDue(userId, now, AccountReset.Delay))
            {
                LogNotRequested();
                return false;
            }

            anchors.BeginReset(userId);

            // The phones need their owner's confirmation again; their grants (outside Postgres) are suspended first.
            deviceGrants.SuspendAccount(userId);
            var held = await unpairings.MarkAsync(context, userId, now, cancellationToken);

            // The credentials go with the data; their write grants (outside Postgres) go first.
            grants.WithdrawAccount(userId);
            await DeleteDataAsync(context, cancellationToken);
            var backToSetup = setupOn && await context.Users.AnyAsync(AwaitsPhone, cancellationToken);
            var unpaired = backToSetup ? await UnpairAllAsync(context, userId, now, cancellationToken) : [];

            context.Notices.Add(NoticeRows.New(userId, NoticeKind.ResetDone, now));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            anchors.FinishReset(userId, now, keepPhoneOptIn: backToSetup);
            unpairings.Finish(userId, held);
            foreach (var phone in unpaired)
            {
                deviceGrants.Withdraw(phone, userId);
            }

            return true;
        });
    }

    // Clears the due time with the keys. Every right-hand side reads the row as it was, so the state and its time change
    // together: an account with a phone paired but not finished, and with phone setup on a ready one whose phone holds the
    // keys, goes back to awaiting its phone.
    private static Task<int> ClaimAsync(VitalStreamDbContext context, DateTimeOffset now, bool setupOn, CancellationToken cancellationToken) =>
        context.Users
            .Where(u => u.ResetDueAt != null && u.ResetDueAt <= now)
            .ExecuteUpdateAsync(
                u => u.SetProperty(x => x.ResetDueAt, (DateTimeOffset?)null)
                    .SetProperty(x => x.IdentityPublicKey, (byte[]?)null)
                    .SetProperty(x => x.WrappedIdentityKey, (byte[]?)null)
                    .SetProperty(x => x.Manifest, (byte[]?)null)
                    .SetProperty(x => x.PhonePin, (byte[]?)null)
                    .SetProperty(x => x.SupersededManifest, (byte[]?)null)
                    .SetProperty(x => x.SupersededAt, (DateTimeOffset?)null)
                    .SetProperty(x => x.ContextDataEnabled, false)
                    .SetProperty(x => x.FirstReadyAt, x => x.AccountState == AccountState.Ready ? x.FirstReadyAt ?? now : x.FirstReadyAt)
                    .SetProperty(
                        x => x.AccountState,
                        x => x.AccountState == AccountState.PhonePaired
                            || (setupOn && x.KeyAuthority == KeyAuthority.Phone && x.AccountState == AccountState.Ready)
                            ? AccountState.AwaitingPhone
                            : x.AccountState)
                    .SetProperty(
                        x => x.AccountStateSince,
                        x => x.AccountState == AccountState.PhonePaired
                            || (setupOn && x.KeyAuthority == KeyAuthority.Phone && x.AccountState == AccountState.Ready)
                            ? now
                            : x.AccountStateSince),
                cancellationToken);

    // Settles anchor intents whose transaction failed or whose finalization was lost, against what the database shows.
    private async Task ReconcileAsync(VitalStreamDbContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var pending = anchors.WithResetIntents();
        if (pending.Count == 0)
        {
            return;
        }

        var rows = await context.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => pending.Contains(u.Id))
            .Select(u => new
            {
                u.Id,
                u.ResetDueAt,
                KeysGone = u.IdentityPublicKey == null && u.Manifest == null && u.PhonePin == null,
                Setup = u.KeyAuthority == KeyAuthority.Phone && u.AccountState == AccountState.AwaitingPhone,
            })
            .ToDictionaryAsync(u => u.Id, cancellationToken);
        foreach (var userId in pending)
        {
            var row = rows.GetValueOrDefault(userId);
            var keep = phoneSetup.Value.Enabled && (row?.Setup ?? false);
            anchors.ReconcileReset(userId, row?.ResetDueAt, row?.KeysGone ?? false, AccountReset.Delay, now, keepPhoneOptIn: keep);
        }
    }

    // An account sent back to setup keeps no phone: each live one is unpaired with a notice, inside the reset's transaction.
    // Their grants are withdrawn after the commit (they are suspended already); after a lost commit reply the grant sweep
    // removes those of unpaired phones, and the authenticator refuses an unpaired phone whatever its grant. The next setup
    // QR enrols anew.
    private static async Task<List<Guid>> UnpairAllAsync(VitalStreamDbContext context, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var phones = await context.Devices.Where(d => d.RevokedAt == null).Select(d => d.Id).ToListAsync(cancellationToken);
        context.Notices.AddRange(phones.Select(id => NoticeRows.New(userId, NoticeKind.DeviceUnpaired, now, deviceId: id)));
        await context.Devices.Where(d => d.RevokedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, now).SetProperty(d => d.PendingTokenHash, (byte[]?)null), cancellationToken);
        return phones;
    }

    // In foreign-key order; the context's filter binds every statement to the one account.
    private static async Task DeleteDataAsync(VitalStreamDbContext context, CancellationToken cancellationToken)
    {
        await context.PendingDeletes.ExecuteDeleteAsync(cancellationToken);
        await context.WriteQueue.ExecuteDeleteAsync(cancellationToken);
        await context.UploadBatches.ExecuteDeleteAsync(cancellationToken);
        await context.Samples.ExecuteDeleteAsync(cancellationToken);
        await context.DataKeys.ExecuteDeleteAsync(cancellationToken);
        await context.KeyWraps.ExecuteDeleteAsync(cancellationToken);
        await context.GroupKeys.ExecuteDeleteAsync(cancellationToken);
        await context.Notices.Where(n => n.CredentialId != null)
            .ExecuteUpdateAsync(u => u.SetProperty(n => n.CredentialId, (Guid?)null), cancellationToken);
        await context.WebhookUsages.ExecuteDeleteAsync(cancellationToken);
        await context.WebhookDeliveries.ExecuteDeleteAsync(cancellationToken);
        await context.Webhooks.ExecuteDeleteAsync(cancellationToken);
        await context.CredentialGrantWraps.ExecuteDeleteAsync(cancellationToken);
        await context.CredentialGrants.ExecuteDeleteAsync(cancellationToken);
        await context.ApiCredentials.ExecuteDeleteAsync(cancellationToken);
        await context.OneTimeTokens
            .Where(t => t.Purpose == TokenPurpose.Pairing || t.Purpose == TokenPurpose.PhoneSetup || t.Purpose == TokenPurpose.RecoveryDevice)
            .ExecuteDeleteAsync(cancellationToken);
        await context.BrowserGrantWraps.ExecuteDeleteAsync(cancellationToken);
        await context.BrowserGrants.ExecuteDeleteAsync(cancellationToken);
        await context.BrowserReaderRequests.ExecuteDeleteAsync(cancellationToken);
        await context.PhoneManifests.ExecuteDeleteAsync(cancellationToken);
        await context.PhoneKeySeals.ExecuteDeleteAsync(cancellationToken);
        await context.PhoneRecoveries.ExecuteDeleteAsync(cancellationToken);
        await context.PhoneKitRenewals.ExecuteDeleteAsync(cancellationToken);
        await context.HistoryRetirements.ExecuteDeleteAsync(cancellationToken);
        await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.NeedsReconfirm, true), cancellationToken);
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Carrying out due resets failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "A reset is due in the database but was not requested through this server long enough ago; it is not carried out")]
    private partial void LogNotRequested();
}
