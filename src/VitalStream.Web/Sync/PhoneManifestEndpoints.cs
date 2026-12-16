// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Sync;

namespace VitalStream.Web.Sync;

/// <summary>
/// <c>/sync/v1/phone-manifest</c>, for accounts whose phone holds the keys (<see cref="KeyAuthority.Phone"/>) only; every
/// other account gets 404, so nothing here changes an account that did not opt in. See docs/phone-keys.md.
/// </summary>
public static class PhoneManifestEndpoints
{
    public static void MapPhoneManifests(this RouteGroupBuilder device)
    {
        device.MapGet("/phone-manifest", GetAsync);
        device.MapPost("/phone-manifest", PostAsync);
        device.MapGet("/phone-manifest/chain", GetChainAsync);
        device.MapPost("/phone-manifest/seals", StoreSealsAsync);
        device.MapPost("/phone-manifest/kit", RenewKitAsync);
        device.MapGet("/phone-manifest/kit", PendingKitAsync);
        device.MapDelete("/phone-manifest/kit", CancelKitAsync);
    }

    /// <summary>
    /// The newest phone-signed manifest with the queue-signing key's freshness statement, once the account has one and the
    /// anchor vouches for it; before that, the signed "no manifest" answer, only when the database holds no manifest and the
    /// anchor agrees (<see cref="ManifestAnchors.HoldsNoManifest"/>). 503 whenever the anchor does not vouch for what the
    /// database holds. An account that still has server-made keys gets 409: moving it comes with the recovery path. Every
    /// request carries the phone's <paramref name="challenge"/> (32 bytes, base64url), which the "no manifest" answer signs,
    /// so it cannot be replayed; without one, or with a malformed one, 400 before anything is read.
    /// </summary>
    private static async Task<IResult> GetAsync(
        string? challenge,
        DeviceCaller caller,
        BoundContextFactory contexts,
        InstanceKeys instance,
        ManifestAnchors anchors,
        SetupPhonePromotion promotion,
        HttpContext http,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (Challenge(challenge) is not { } nonce)
        {
            return Results.BadRequest();
        }

        await using var context = contexts.For(caller.UserId);
        var account = await context.Users
            .Select(u => new { u.KeyAuthority, u.Manifest, u.PhonePin })
            .SingleAsync(cancellationToken);
        if (account.KeyAuthority != KeyAuthority.Phone || account.Manifest is not null)
        {
            return account.KeyAuthority != KeyAuthority.Phone ? Results.NotFound() : Results.Conflict();
        }

        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, caller.UserId, account.PhonePin, cancellationToken);
        var issuedAt = time.GetUtcNow().ToUnixTimeMilliseconds();
        if (vouched && head is not null)
        {
            // The setup phone reads this after a setup whose reply it lost: once the account is ready, it is an ordinary phone.
            await promotion.SettleAsync(caller.UserId, caller.DeviceId, cancellationToken);
            var freshness = SyncFreshness.Sign(instance.QueueSigningKey, caller.UserId, head.Row.Signed, issuedAt);
            return Results.Ok(new PhoneManifestView(head.Row.Signed, issuedAt, freshness, instance.QueueSigningPublicKey));
        }

        if (!vouched || !anchors.HoldsNoManifest(caller.UserId))
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        return Results.Ok(new PhoneManifestView(
            null,
            issuedAt,
            NoManifestStatement.Sign(instance.QueueSigningKey, caller.UserId, issuedAt, nonce),
            instance.QueueSigningPublicKey));
    }

    // The phone's challenge: exactly 32 bytes in base64url without padding; null when absent or anything else.
    private static byte[]? Challenge(string? text)
    {
        if (text is null || text.Length != 43)
        {
            return null;
        }

        try
        {
            var bytes = Base64Url.DecodeFromChars(text);
            return bytes.Length == NoManifestStatement.ChallengeSize && Base64Url.EncodeToString(bytes) == text ? bytes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// The manifests after counter <paramref name="after"/>, for a reader that is behind: only rows on the chain that ends in
    /// the head the anchor vouches for (<see cref="PhoneManifestHistory"/>). An empty list with head counter 0 only where
    /// the signed "no manifest" answer would be given; 503 whenever the anchor does not vouch for the head or the stored
    /// rows break the chain; 400 for a missing or negative counter. 404 and 409 as for <c>GET /phone-manifest</c>.
    /// </summary>
    private static async Task<IResult> GetChainAsync(
        long? after,
        DeviceCaller caller,
        BoundContextFactory contexts,
        ManifestAnchors anchors,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (after is not >= 0)
        {
            return Results.BadRequest();
        }

        await using var context = contexts.For(caller.UserId);
        var account = await context.Users.Select(u => new { u.KeyAuthority, u.Manifest, u.PhonePin }).SingleAsync(cancellationToken);
        if (account.KeyAuthority != KeyAuthority.Phone)
        {
            return Results.NotFound();
        }

        if (account.Manifest is not null)
        {
            return Results.Conflict();
        }

        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, caller.UserId, account.PhonePin, cancellationToken);
        if (vouched && head is null && anchors.HoldsNoManifest(caller.UserId))
        {
            return Results.Ok(new PhoneManifestChainView([], 0));
        }

        // A moved account's phone chain starts at its change 2, after the last server manifest: from there on.
        var from = Math.Max(after.Value, anchors.MovedAtCounterOf(caller.UserId) ?? 0);
        var chain = head is null ? null : await PhoneManifestHistory.ReadAfterAsync(context, head, from, cancellationToken);
        return chain is null
            ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
            : Results.Ok(new PhoneManifestChainView(chain, head!.Row.Counter));
    }

    /// <summary>
    /// Phone-signed manifests, oldest first: each one checked against the one before by the shared verifier, the new ones
    /// stored and anchored together. 200 with the newest counter and hash; 409 with the rule that refused one (nothing of the
    /// request is stored); 400 without manifests or with more than <see cref="PhoneManifestIntake.MaxPerRequest"/>; 429
    /// past <see cref="PhoneManifestIntake.MaxPerDay"/> new ones a day.
    /// </summary>
    private static async Task<IResult> PostAsync(
        PhoneManifestUpload body,
        DeviceCaller caller,
        PhoneManifestIntake intake,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        return Answer(await intake.AcceptAsync(caller.UserId, caller.DeviceId, body.Manifests, cancellationToken));
    }

    /// <summary>
    /// The seals of group keys the pinned phone adds with its next change 0, sent before that manifest
    /// (<see cref="PhoneGroupSeals"/>): 204; 400 malformed; 403 from another device; 404 for an account the server holds
    /// the keys of; 409 <c>listed</c> for a group the pin lists or an epoch or key it could not list next; 503 unvouched.
    /// </summary>
    private static async Task<IResult> StoreSealsAsync(
        PhoneGroupSealUpload? body,
        DeviceCaller caller,
        PhoneGroupSeals seals,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        return await seals.StoreAsync(caller.UserId, caller.DeviceId, body?.Seals, cancellationToken) switch
        {
            PhoneGroupSealsOutcome.Stored => Results.NoContent(),
            PhoneGroupSealsOutcome.BadRequest => Results.BadRequest(),
            PhoneGroupSealsOutcome.Forbidden => Results.StatusCode(StatusCodes.Status403Forbidden),
            PhoneGroupSealsOutcome.NotPhoneAccount => Results.NotFound(),
            PhoneGroupSealsOutcome.Refused => Results.Json(
                new PhoneManifestRefused(PhoneGroupSeals.ListedReason), statusCode: StatusCodes.Status409Conflict),
            _ => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
        };
    }

    /// <summary>
    /// A new recovery kit: the pinned phone's change 4 with the new epoch's seals and recovery seal. With the owner's proof of
    /// the current code, taken as by <see cref="PostAsync"/> (200; 409 <c>code</c> or <c>seals</c>, nothing stored); without
    /// it, held 24 hours (202 with <c>dueAt</c>; 409 <c>kit_pending</c> when another one waits).
    /// </summary>
    private static async Task<IResult> RenewKitAsync(
        KitRenewalRequest? body,
        DeviceCaller caller,
        PhoneKitRenewals renewals,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var renewal = await renewals.RenewAsync(caller.UserId, caller.DeviceId, body, cancellationToken);
        return renewal.DueAt is { } due ? Results.Json(new { dueAt = due }, statusCode: StatusCodes.Status202Accepted) : Answer(renewal.Result);
    }

    /// <summary>The waiting new kit, for the phone that asked: its change's hash and when it is due; 404 when none waits.</summary>
    private static async Task<IResult> PendingKitAsync(
        DeviceCaller caller, PendingKitRenewals pending, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        return await pending.StatusAsync(caller.UserId, caller.DeviceId, cancellationToken) is { } waiting
            ? Results.Ok(new { manifestHash = waiting.ManifestHash, dueAt = waiting.DueAt })
            : Results.NotFound();
    }

    /// <summary>The phone cancels its waiting new kit: 204, or 404 when none waits for it.</summary>
    private static async Task<IResult> CancelKitAsync(DeviceCaller caller, PendingKitRenewals pending, CancellationToken cancellationToken) =>
        await pending.CancelAsync(caller.UserId, caller.DeviceId, cancellationToken) ? Results.NoContent() : Results.NotFound();

    private static IResult Answer(PhoneIntakeResult result) =>
        result.Outcome switch
        {
            PhoneIntakeOutcome.Accepted => Results.Ok(new PhoneManifestReceipt(result.Counter, result.Hash!)),
            PhoneIntakeOutcome.Refused => Results.Json(new PhoneManifestRefused(result.Reason!), statusCode: StatusCodes.Status409Conflict),
            PhoneIntakeOutcome.BadRequest => Results.BadRequest(),
            PhoneIntakeOutcome.TooMany => Results.StatusCode(StatusCodes.Status429TooManyRequests),
            PhoneIntakeOutcome.NotPhoneAccount => Results.NotFound(),
            _ => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
        };
}
