// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// Queues API writes for the phone. A write is checked against the allow-list, ranges and times
/// (<see cref="WriteRules"/>), then against the credential's current state, never against what its secret opens: the
/// credential must be in <see cref="WriteGrants"/> (outside Postgres), its write scopes must cover the type (a group
/// scope covers only the group's standard types), its key epoch must be the account's and the one the manifest anchor
/// records. The write goes to the account's newest active phone that is recorded with its stored key in
/// <see cref="DeviceGrants"/> (outside Postgres), sealed to that phone's key and signed with the
/// queue-signing key. A restricted type needs the owner's confirmation on the phone for every write; a standard type for
/// the first write of each credential and type that the phone applied, then it is applied without asking. The phone
/// keeps its own tiers and wins. Everything runs under the account lock, so idempotency and the daily budget cannot race.
/// </summary>
public sealed class WriteQueue(
    BoundContextFactory contexts,
    WriteGrants grants,
    DeviceGrants devices,
    WriteSigning signing,
    WriteRequestMac macs,
    ManifestAnchors anchors,
    TimeProvider time)
{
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

        if (!CredentialScopes.WritableTypes(credential.Scopes).Contains(request.Type, StringComparer.Ordinal))
        {
            return WriteResult.Of(WriteOutcome.Forbidden);
        }

        var mac = macs.ForCreate(credential.Id, request);
        await using var outer = contexts.For(credential.UserId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(() => SaveAsync(credential, request, mac, cancellationToken));
    }

    // Repeat-safe: a repeat after a lost commit reply finds the write by its idempotency key and returns it.
    private async Task<WriteResult> SaveAsync(ApiCredential credential, WriteRequest request, byte[] mac, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(credential.UserId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await AccountLock.TakeAsync(context, credential.UserId, cancellationToken) != credential.KeyEpoch)
        {
            return WriteResult.Of(WriteOutcome.Forbidden);
        }

        var existing = await context.WriteQueue.AsNoTracking()
            .SingleOrDefaultAsync(w => w.CredentialId == credential.Id && w.IdempotencyKey == request.IdempotencyKey, cancellationToken);
        if (existing is not null)
        {
            return CryptographicOperations.FixedTimeEquals(existing.RequestMac, mac) ? new WriteResult(WriteOutcome.Repeated, existing) : WriteResult.Of(WriteOutcome.KeyReused);
        }

        if (await RefusalAsync(context, credential, WriteRules.TierOf(request.Type), cancellationToken) is { } refusal)
        {
            return WriteResult.Of(refusal);
        }

        var now = time.GetUtcNow();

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
            return WriteResult.Of(WriteOutcome.NoDevice);
        }

        var write = await NewWriteAsync(context, credential, request, device, mac, now, cancellationToken);
        context.WriteQueue.Add(write);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new WriteResult(WriteOutcome.Queued, write);
    }

    // The manifest anchor (outside Postgres) must vouch for the account's keys at the credential's epoch, and the
    // credential's daily budget and its pending caps must have room.
    private async Task<WriteOutcome?> RefusalAsync(VitalStreamDbContext context, ApiCredential credential, WriteTier tier, CancellationToken cancellationToken)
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

        var waiting = context.WriteQueue.Where(w => w.CredentialId == credential.Id && (w.Status == WriteStatus.Pending || w.Status == WriteStatus.Leased));
        if (await waiting.CountAsync(cancellationToken) >= WritePolicy.MaxPending
            || (tier == WriteTier.Restricted && await waiting.CountAsync(w => w.Tier == WriteTier.Restricted, cancellationToken) >= WritePolicy.MaxPendingRestricted))
        {
            return WriteOutcome.TooManyPending;
        }

        return null;
    }

    private async Task<QueuedWrite> NewWriteAsync(
        VitalStreamDbContext context,
        ApiCredential credential,
        WriteRequest request,
        Device device,
        byte[] mac,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var tier = WriteRules.TierOf(request.Type);
        var confirmed = tier == WriteTier.Standard && await context.WriteQueue.AnyAsync(
            w => w.CredentialId == credential.Id && w.Type == request.Type && w.Operation == WriteOperation.Create && w.Status == WriteStatus.Applied,
            cancellationToken);
        var write = new QueuedWrite
        {
            Id = Guid.NewGuid(),
            UserId = credential.UserId,
            DeviceId = device.Id,
            CredentialId = credential.Id,
            IdempotencyKey = request.IdempotencyKey,
            Operation = WriteOperation.Create,
            Type = request.Type,
            Tier = tier,
            Confirmation = tier == WriteTier.Restricted ? ConfirmationMode.Every : confirmed ? ConfirmationMode.Auto : ConfirmationMode.FirstUse,
            Status = WriteStatus.Pending,
            RequestMac = mac,
            CreatedAt = now,
            ExpiresAt = DateTimeOffset.FromUnixTimeMilliseconds((now + WritePolicy.Lifetime).ToUnixTimeMilliseconds()),
            HpkeEnc = [],
            PayloadCiphertext = [],
            PayloadHash = [],
            Signature = [],
        };
        signing.SealAndSign(write, device.PublicKey, WritePayload.ForCreate(write.Id, credential, request));
        return write;
    }
}
