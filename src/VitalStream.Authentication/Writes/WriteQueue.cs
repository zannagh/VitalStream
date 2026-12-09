// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Push;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// Queues API writes for the phone. A write is checked against the allow-list, ranges and times
/// (<see cref="WriteRules"/>), then against the credential's current state, never against what its secret opens: the
/// credential must be in <see cref="WriteGrants"/> (outside Postgres), its write scopes must cover the type (a group
/// scope covers only the group's standard types), its key epoch must be the account's and the one the manifest anchor
/// records. A create goes to the account's newest active phone that is recorded with its stored key in
/// <see cref="DeviceGrants"/> (outside Postgres); a delete only targets a sample this same credential
/// wrote (verified when it came back in an upload) and goes to the phone that uploaded it, under the same device checks. Items are sealed to that
/// phone's key and signed with the queue-signing key. A restricted type needs the owner's confirmation on the phone for
/// every write; a standard type for the first create (and the first delete) of each credential and type that the phone
/// applied. The phone keeps its own tiers and wins. A queued write asks for a silent hint to its phone
/// (<see cref="PushHints"/>; nothing happens without APNs). Everything runs under the account lock, so idempotency and the daily
/// budget cannot race.
/// </summary>
public sealed class WriteQueue(
    BoundContextFactory contexts,
    WriteGrants grants,
    DeviceGrants devices,
    WriteSigning signing,
    WriteRequestMac macs,
    ManifestAnchors anchors,
    PushHints hints,
    TimeProvider time)
{
    private delegate Task<(WriteOutcome? Refusal, QueuedWrite? Write)> Plan(VitalStreamDbContext context, DateTimeOffset now);

    public async Task<WriteResult> EnqueueAsync(ApiCredential credential, WriteRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentNullException.ThrowIfNull(request);
        if (!grants.Allows(credential.Id, credential.UserId))
        {
            return WriteResult.Of(WriteOutcome.Forbidden);
        }

        if (!WriteRules.IsValid(request, time.GetUtcNow()))
        {
            return WriteResult.Of(WriteOutcome.Invalid);
        }

        if (!MayWrite(credential, request.Type))
        {
            return WriteResult.Of(WriteOutcome.Forbidden);
        }

        var mac = macs.ForCreate(credential.Id, request);
        return await RunAsync(credential, request.IdempotencyKey, mac, WriteRules.TierOf(request.Type), (context, now) => PlanCreateAsync(context, credential, request, mac, now, cancellationToken), cancellationToken);
    }

    /// <summary>Queues the deletion of <paramref name="sampleUuid"/>, which this credential must have written.</summary>
    public async Task<WriteResult> EnqueueDeleteAsync(ApiCredential credential, Guid sampleUuid, string idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credential);
        if (!grants.Allows(credential.Id, credential.UserId))
        {
            return WriteResult.Of(WriteOutcome.Forbidden);
        }

        var mac = macs.ForDelete(credential.Id, idempotencyKey, sampleUuid);
        return await RunAsync(credential, idempotencyKey, mac, null, (context, now) => PlanDeleteAsync(context, credential, sampleUuid, idempotencyKey, mac, now, cancellationToken), cancellationToken);
    }

    private static bool MayWrite(ApiCredential credential, string type) =>
        WritableTypes.TryGet(type, out _) && CredentialScopes.WritableTypes(credential.Scopes).Contains(type, StringComparer.Ordinal);

    // Repeat-safe: a repeat after a lost commit reply finds the write by its idempotency key and returns it.
    // A delete's tier is known only once its target is found; the plan checks the restricted cap for it.
    private async Task<WriteResult> RunAsync(ApiCredential credential, string key, byte[] mac, WriteTier? tier, Plan plan, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(credential.UserId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(credential.UserId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            if (await AccountLock.TakeAsync(context, credential.UserId, cancellationToken) != credential.KeyEpoch)
            {
                return WriteResult.Of(WriteOutcome.Forbidden);
            }

            // Under phone keys only a write the client signed may reach the phone; until the intake checks that, none does.
            if (await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
            {
                return WriteResult.Of(WriteOutcome.Unsigned);
            }

            if (await context.ApiCredentials.AnyAsync(c => c.Id == credential.Id && c.MutedAt != null, cancellationToken))
            {
                return WriteResult.Of(WriteOutcome.Muted);
            }

            var existing = await context.WriteQueue.AsNoTracking()
                .SingleOrDefaultAsync(w => w.CredentialId == credential.Id && w.IdempotencyKey == key, cancellationToken);
            if (existing is not null)
            {
                return CryptographicOperations.FixedTimeEquals(existing.RequestMac, mac) ? new WriteResult(WriteOutcome.Repeated, existing) : WriteResult.Of(WriteOutcome.KeyReused);
            }

            if (await RefusalAsync(context, credential, tier, cancellationToken) is { } refusal)
            {
                return WriteResult.Of(refusal);
            }

            var (planned, write) = await plan(context, time.GetUtcNow());
            if (planned is not null || write is null)
            {
                return WriteResult.Of(planned ?? WriteOutcome.NoDevice);
            }

            context.WriteQueue.Add(write);
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            hints.Notify(write.UserId, write.DeviceId);
            return new WriteResult(WriteOutcome.Queued, write);
        });
    }

    // The manifest anchor (outside Postgres) must vouch for the account's keys at the credential's epoch, and the
    // credential's daily budget and its pending caps must have room.
    private async Task<WriteOutcome?> RefusalAsync(VitalStreamDbContext context, ApiCredential credential, WriteTier? tier, CancellationToken cancellationToken)
    {
        var manifest = await context.Users.Select(u => u.Manifest).SingleAsync(cancellationToken);
        var anchor = manifest is null ? null : anchors.Check(credential.UserId, manifest);
        if (anchor is null)
        {
            return WriteOutcome.Unanchored;
        }

        if (anchor.KeyEpoch != credential.KeyEpoch)
        {
            return WriteOutcome.Forbidden;
        }

        var since = time.GetUtcNow() - TimeSpan.FromDays(1);
        var today = await context.WriteQueue.CountAsync(w => w.CredentialId == credential.Id && w.CreatedAt > since, cancellationToken);
        if (today >= WritePolicy.WritesPerDay)
        {
            return WriteOutcome.OverBudget;
        }

        return await PendingCapAsync(context, credential, tier, cancellationToken);
    }

    // At most MaxPending writes of the credential wait for the phone at once, and MaxPendingRestricted of restricted types.
    private static async Task<WriteOutcome?> PendingCapAsync(VitalStreamDbContext context, ApiCredential credential, WriteTier? tier, CancellationToken cancellationToken)
    {
        var waiting = context.WriteQueue.Where(w => w.CredentialId == credential.Id && (w.Status == WriteStatus.Pending || w.Status == WriteStatus.Leased));
        if (await waiting.CountAsync(cancellationToken) >= WritePolicy.MaxPending
            || (tier == WriteTier.Restricted && await waiting.CountAsync(w => w.Tier == WriteTier.Restricted, cancellationToken) >= WritePolicy.MaxPendingRestricted))
        {
            return WriteOutcome.TooManyPending;
        }

        return null;
    }

    private async Task<(WriteOutcome? Refusal, QueuedWrite? Write)> PlanCreateAsync(
        VitalStreamDbContext context,
        ApiCredential credential,
        WriteRequest request,
        byte[] mac,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // The newest active phone whose stored key is the one recorded at its pairing, outside the database. Rows someone
        // inserted or revived there are skipped however many there are: the grant filter runs before anything is cut off,
        // reading newest first and stopping at the first granted phone.
        Device? device = null;
        await foreach (var candidate in context.Devices.AsNoTracking().Active(now).OrderByDescending(d => d.CreatedAt).AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            if (devices.Allows(candidate))
            {
                device = candidate;
                break;
            }
        }

        if (device is null)
        {
            return (WriteOutcome.NoDevice, null);
        }

        var confirmation = await ConfirmationAsync(context, credential, request.Type, WriteOperation.Create, cancellationToken);
        var write = NewWrite(credential, request.IdempotencyKey, WriteOperation.Create, request.Type, device.Id, mac, confirmation, now);
        (write.StartUs, write.EndUs) = (request.StartUs, request.EndUs);
        signing.SealAndSign(write, device.PublicKey, WritePayload.ForCreate(write.Id, credential, request));
        return (null, write);
    }

    private async Task<(WriteOutcome? Refusal, QueuedWrite? Write)> PlanDeleteAsync(
        VitalStreamDbContext context,
        ApiCredential credential,
        Guid sampleUuid,
        string key,
        byte[] mac,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var target = await context.Samples.AsNoTracking()
            .Where(s => s.Uuid == sampleUuid && s.WriteCredentialId == credential.Id && s.DeletedAt == null)
            .Select(s => new { s.Type, s.UploadedByDevice })
            .SingleOrDefaultAsync(cancellationToken);
        if (target is null)
        {
            return (WriteOutcome.NotFound, null);
        }

        if (!MayWrite(credential, target.Type))
        {
            return (WriteOutcome.Forbidden, null);
        }

        if (WriteRules.TierOf(target.Type) == WriteTier.Restricted
            && await PendingCapAsync(context, credential, WriteTier.Restricted, cancellationToken) is { } capped)
        {
            return (capped, null);
        }

        var device = await context.Devices.AsNoTracking().Active(now)
            .SingleOrDefaultAsync(d => d.Id == target.UploadedByDevice, cancellationToken);
        if (device is null || !devices.Allows(device))
        {
            return (WriteOutcome.NoDevice, null);
        }

        var confirmation = await ConfirmationAsync(context, credential, target.Type, WriteOperation.Delete, cancellationToken);
        var write = NewWrite(credential, key, WriteOperation.Delete, target.Type, device.Id, mac, confirmation, now);
        write.TargetSampleUuid = sampleUuid;
        signing.SealAndSign(write, device.PublicKey, WritePayload.ForDelete(write.Id, credential, target.Type, sampleUuid));
        return (null, write);
    }

    private static async Task<ConfirmationMode> ConfirmationAsync(
        VitalStreamDbContext context,
        ApiCredential credential,
        string type,
        WriteOperation operation,
        CancellationToken cancellationToken)
    {
        if (WriteRules.TierOf(type) == WriteTier.Restricted)
        {
            return ConfirmationMode.Every;
        }

        var confirmed = await context.WriteQueue.AnyAsync(
            w => w.CredentialId == credential.Id && w.Type == type && w.Operation == operation && w.Status == WriteStatus.Applied,
            cancellationToken);
        return confirmed ? ConfirmationMode.Auto : ConfirmationMode.FirstUse;
    }

    private static QueuedWrite NewWrite(
        ApiCredential credential,
        string key,
        WriteOperation operation,
        string type,
        Guid deviceId,
        byte[] mac,
        ConfirmationMode confirmation,
        DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        UserId = credential.UserId,
        DeviceId = deviceId,
        CredentialId = credential.Id,
        IdempotencyKey = key,
        Operation = operation,
        Type = type,
        Tier = WriteRules.TierOf(type),
        Confirmation = confirmation,
        Status = WriteStatus.Pending,
        RequestMac = mac,
        CreatedAt = now,
        ExpiresAt = DateTimeOffset.FromUnixTimeMilliseconds((now + WritePolicy.Lifetime).ToUnixTimeMilliseconds()),
        HpkeEnc = [],
        PayloadCiphertext = [],
        PayloadHash = [],
        Signature = [],
    };
}
