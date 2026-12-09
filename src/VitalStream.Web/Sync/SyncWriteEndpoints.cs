// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Writes;

namespace VitalStream.Web.Sync;

/// <summary>
/// <c>GET /sync/v1/writes</c> leases the phone's next queued writes; <c>POST /sync/v1/writes/{id}/ack</c> reports one
/// applied or rejected; <c>PUT</c> and <c>DELETE /sync/v1/consumers/{credentialId}/mute</c> mute and unmute a consumer.
/// A device waiting for its owner's confirmation after a reset gets 403.
/// </summary>
public static class SyncWriteEndpoints
{
    public static void MapSyncWrites(this RouteGroupBuilder device)
    {
        device.MapGet("/writes", FetchAsync);
        device.MapPost("/writes/{id:guid}/ack", AckAsync);
        device.MapPut("/consumers/{credentialId:guid}/mute", (Guid credentialId, DeviceCaller caller, ConsumerMutes mutes, CancellationToken ct) => MuteAsync(credentialId, true, caller, mutes, ct));
        device.MapDelete("/consumers/{credentialId:guid}/mute", (Guid credentialId, DeviceCaller caller, ConsumerMutes mutes, CancellationToken ct) => MuteAsync(credentialId, false, caller, mutes, ct));
    }

    private static async Task<IResult> FetchAsync(DeviceCaller caller, WriteLeases leases, BoundContextFactory contexts, CancellationToken cancellationToken)
    {
        if (caller.NeedsReconfirm)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var writes = await leases.LeaseAsync(caller.UserId, caller.DeviceId, cancellationToken);
        if (writes is null)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        // A signed write goes with its client's write grant as stored now; the phone checks it against its own manifest.
        var signers = writes.Where(w => w.ClientSignature is not null).Select(w => w.CredentialId).Distinct().ToList();
        await using var context = contexts.For(caller.UserId);
        var grants = signers.Count == 0 ? [] : await context.CredentialGrants.AsNoTracking()
            .Where(g => signers.Contains(g.CredentialId)).ToDictionaryAsync(g => g.CredentialId, g => g.Signed, cancellationToken);
        return Results.Ok(new { writes = writes.Select(w => View(w, grants.GetValueOrDefault(w.CredentialId))).ToList() });
    }

    private static async Task<IResult> AckAsync(Guid id, AckRequest body, DeviceCaller caller, WriteLeases leases, CancellationToken cancellationToken)
    {
        if (caller.NeedsReconfirm)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (ToAck(body) is not { } ack)
        {
            return Results.UnprocessableEntity();
        }

        return await leases.AckAsync(caller.UserId, caller.DeviceId, id, ack, cancellationToken) switch
        {
            AckOutcome.Recorded => Results.NoContent(),
            AckOutcome.NotFound => Results.NotFound(),
            AckOutcome.Conflict => Results.Conflict(),
            AckOutcome.Forbidden => Results.StatusCode(StatusCodes.Status403Forbidden),
            _ => Results.UnprocessableEntity(),
        };
    }

    private static async Task<IResult> MuteAsync(Guid credentialId, bool mute, DeviceCaller caller, ConsumerMutes mutes, CancellationToken cancellationToken)
    {
        if (caller.NeedsReconfirm)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return await mutes.SetAsync(caller.UserId, caller.DeviceId, credentialId, mute, cancellationToken) ? Results.NoContent() : Results.NotFound();
    }

    private static WriteAck? ToAck(AckRequest body) => body.Outcome switch
    {
        "applied" when body.Reason is null => new WriteAck(true, body.SampleUuid, null),
        "rejected" when body.SampleUuid is null && Reason(body.Reason) is { } reason => new WriteAck(false, null, reason),
        _ => null,
    };

    private static WriteRejection? Reason(string? reason) => reason switch
    {
        "declined" => WriteRejection.Declined,
        "bad-signature" => WriteRejection.BadSignature,
        "not-allowed" => WriteRejection.NotAllowed,
        "target-mismatch" => WriteRejection.TargetMismatch,
        "failed" => WriteRejection.Failed,
        _ => null,
    };

    private static SyncWriteView View(QueuedWrite write, byte[]? grant) => new(
        write.Id,
        write.CredentialId,
        WriteSigning.Operation(write.Operation),
        write.Type,
        write.Tier == WriteTier.Restricted ? WriteItemSigner.Restricted : WriteItemSigner.Standard,
        WriteSigning.Confirmation(write.Confirmation),
        write.ExpiresAt.ToUnixTimeMilliseconds(),
        write.HpkeEnc,
        write.PayloadCiphertext,
        write.Signature,
        write.ClientSignature,
        write.ClientSignedAtMs,
        write.ClientSignature is null ? null : grant);
}
