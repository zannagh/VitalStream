// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Push;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Writes;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// Queues API writes for the phone. A write is checked against the allow-list, ranges and times
/// (<see cref="WriteRules"/>), then against the credential's current state, never against what its secret opens: the
/// credential must be in <see cref="WriteGrants"/> (outside Postgres), its write scopes must cover the type (a group
/// scope covers only the group's standard types), and the account's phone must hold its keys and have approved the
/// client's signed write (<see cref="ClientWriteCheck"/>). A create goes to the account's newest active phone that is
/// recorded with its stored key in <see cref="DeviceGrants"/> (outside Postgres); a delete only targets a sample this same credential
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
    ClientWriteCheck clients,
    WriteBudget budget,
    PushHints hints,
    TimeProvider time)
{
    private delegate Task<(WriteOutcome? Refusal, QueuedWrite? Write)> Plan(VitalStreamDbContext context, DateTimeOffset now);

    /// <summary>
    /// Queues a new sample. <paramref name="signedAtMs"/> and <paramref name="signature"/> are the client's own signature,
    /// which an account whose phone holds the keys requires.
    /// </summary>
    public async Task<WriteResult> EnqueueAsync(
        ApiCredential credential, WriteRequest request, CancellationToken cancellationToken, long? signedAtMs = null, byte[]? signature = null)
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

        // Built only after the rules held, so a value that is not finite is never put into a message.
        var signed = signedAtMs is { } at && signature is not null
            ? new ClientSigned(ClientWriteSignature.CreateMessage(new ClientWrite(
                credential.UserId, credential.Id, request.IdempotencyKey, request.Type, request.StartUs, request.EndUs, request.Value,
                request.Unit, request.CycleStart, at)), at, signature)
            : null;
        var mac = macs.ForCreate(credential.Id, request);
        var run = new Run(credential, request.IdempotencyKey, mac, WriteRules.TierOf(request.Type), signed, request.Type);
        return await RunAsync(run, (context, now) => PlanCreateAsync(context, credential, request, mac, now, cancellationToken), cancellationToken);
    }

    /// <summary>Queues the deletion of <paramref name="sampleUuid"/>, which this credential must have written.</summary>
    public async Task<WriteResult> EnqueueDeleteAsync(
        ApiCredential credential, Guid sampleUuid, string idempotencyKey, CancellationToken cancellationToken, long? signedAtMs = null, byte[]? signature = null)
    {
        ArgumentNullException.ThrowIfNull(credential);
        if (!grants.Allows(credential.Id, credential.UserId))
        {
            return WriteResult.Of(WriteOutcome.Forbidden);
        }

        var signed = signedAtMs is { } at && signature is not null
            ? new ClientSigned(ClientWriteSignature.DeleteMessage(credential.UserId, credential.Id, idempotencyKey, sampleUuid, at), at, signature)
            : null;
        var mac = macs.ForDelete(credential.Id, idempotencyKey, sampleUuid);
        var run = new Run(credential, idempotencyKey, mac, null, signed, null);
        return await RunAsync(run, (context, now) => PlanDeleteAsync(context, credential, sampleUuid, idempotencyKey, mac, now, cancellationToken), cancellationToken);
    }

    private static bool MayWrite(ApiCredential credential, string type) =>
        WritableTypes.TryGet(type, out _) && CredentialScopes.WritableTypes(credential.Scopes).Contains(type, StringComparer.Ordinal);

    // Repeat-safe: a repeat after a lost commit reply finds the write by its idempotency key and returns it.
    // A delete's tier is known only once its target is found; the plan checks the restricted cap for it.
    private async Task<WriteResult> RunAsync(Run run, Plan plan, CancellationToken cancellationToken)
    {
        var userId = run.Credential.UserId;
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            await AccountLock.TakeAsync(context, userId, cancellationToken);
            if (await EarlyResultAsync(context, run, cancellationToken) is { } early)
            {
                return early;
            }

            var (planned, write) = await plan(context, time.GetUtcNow());
            if (planned is not null || write is null)
            {
                return WriteResult.Of(planned ?? WriteOutcome.NoDevice);
            }

            (write.ClientSignature, write.ClientSignedAtMs) = (run.Signed?.Signature, run.Signed?.SignedAtMs);
            context.WriteQueue.Add(write);
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            hints.Notify(write.UserId, write.DeviceId);
            return new WriteResult(WriteOutcome.Queued, write);
        });
    }

    // What answers a write before anything is planned (a refusal, or the earlier write it repeats); null when nothing does.
    private async Task<WriteResult?> EarlyResultAsync(VitalStreamDbContext context, Run run, CancellationToken cancellationToken)
    {
        var (credential, key, mac, tier) = (run.Credential, run.Key, run.Mac, run.Tier);

        // The write grant, checked against the manifest the anchor vouches for, decides; and only a write the client
        // signed may reach the phone. An account that does not read as phone-keyed (a server manifest still stored,
        // say) takes no write.
        var refused = await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken)
            ? await clients.RefusalAsync(context, credential, run.Signed, run.Type, cancellationToken)
            : WriteOutcome.Forbidden;
        if (refused is { } refusedFirst)
        {
            return WriteResult.Of(refusedFirst);
        }

        if (await context.ApiCredentials.AnyAsync(c => c.Id == credential.Id && c.MutedAt != null, cancellationToken))
        {
            return WriteResult.Of(WriteOutcome.Muted);
        }

        var existing = await context.WriteQueue.AsNoTracking()
            .SingleOrDefaultAsync(w => w.CredentialId == credential.Id && w.IdempotencyKey == key, cancellationToken);
        if (existing is not null)
        {
            return CryptographicOperations.FixedTimeEquals(existing.RequestMac, mac)
                ? new WriteResult(WriteOutcome.Repeated, existing)
                : WriteResult.Of(WriteOutcome.KeyReused);
        }

        return await budget.RefusalAsync(context, credential, tier, cancellationToken) is { } refusal ? WriteResult.Of(refusal) : null;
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
            && await WritePendingCaps.RefusalAsync(context, credential, WriteTier.Restricted, cancellationToken) is { } capped)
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
        signing.SealAndSign(write, device.PublicKey, WritePayload.ForDelete(write.Id, credential, target.Type, sampleUuid, key));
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
