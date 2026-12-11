// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Hosting;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Devices;

/// <summary>
/// Pairing and unpairing from a session. Both need the owner's step-up (<see cref="OwnerStepUpFilter"/>). A pairing
/// code is for an account with server-held keys only: the web page shows it as a QR code, or a phone asks for one with
/// <see cref="PairingRequest.EndSession"/>. An account whose phone holds the keys pairs by its setup or recovery QR
/// (409 <c>phone_keys</c> here).
/// </summary>
public static class DeviceEndpoints
{
    public static void MapDevices(this RouteGroupBuilder account)
    {
        account.MapPost("/devices/pairing", PairAsync).RequireOwnerStepUp();
        account.MapGet("/devices", ListAsync);
        account.MapDelete("/devices/{id:guid}", UnpairAsync).RequireServerKeysAndStepUp();
    }

    /// <summary>The answer to an unpairing: 204 also for a repeat, 409 for the last device while a reset or deletion is pending.</summary>
    internal static IResult ToResult(UnpairOutcome outcome) => outcome switch
    {
        UnpairOutcome.Unpaired or UnpairOutcome.AlreadyUnpaired => Results.NoContent(),
        UnpairOutcome.LastCanceller => Results.Conflict(),
        _ => Results.NotFound(),
    };

    internal static async Task<IResult> PairAsync(
        HttpContext http,
        PairingRequest? body,
        RequestUser user,
        PairingCodes codes,
        InstanceKeys instance,
        SessionStore sessions,
        PendingRotations rotations,
        KeyVault vault,
        PhoneKeyedAccount phoneKeyed,
        IOptions<HostingOptions> hosting,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (await phoneKeyed.IsAsync(cancellationToken))
        {
            return PhoneKeysRefusal.Result();
        }

        var userId = user.UserId!.Value;
        if (!WebOrigin.TryNormalize(hosting.Value.PublicOrigin, out var serverUrl))
        {
            return Results.Conflict();
        }

        if (await codes.IssueAsync(userId, cancellationToken) is not { } issued)
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        if (body?.EndSession == true)
        {
            var sessionId = user.SessionId!.Value;
            await sessions.RevokeAsync(userId, sessionId, cancellationToken);
            rotations.DropSession(sessionId);
            vault.Lock(sessionId);
            SessionCookie.Clear(http.Response);
        }

        return Results.Ok(new PairingOffer(
            serverUrl,
            issued.Code,
            issued.ExpiresAt,
            Fingerprint(SigningKeys.IdentityRole, issued.IdentityPublicKey),
            Fingerprint(SigningKeys.QueueSigningRole, instance.QueueSigningPublicKey)));
    }

    internal static async Task<IResult> ListAsync(
        RequestUser user,
        IDbContextFactory<VitalStreamDbContext> contexts,
        CancellationToken cancellationToken)
    {
        if (user.UserId is null)
        {
            return Results.Unauthorized();
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var devices = await context.Devices.AsNoTracking()
            .OrderByDescending(d => d.CreatedAt)
            .Select(d => new DeviceView(d.Id, d.Model, d.OsVersion, d.CreatedAt, d.ExpiresAt, d.RevokedAt, d.NeedsReconfirm))
            .ToListAsync(cancellationToken);
        return Results.Ok(devices);
    }

    internal static async Task<IResult> UnpairAsync(Guid id, RequestUser user, DeviceUnpairing unpairing, CancellationToken cancellationToken)
    {
        var outcome = await unpairing.UnpairAsync(user.UserId!.Value, id, NoticeKind.DeviceUnpaired, cancellationToken);
        return ToResult(outcome);
    }

    private static string Fingerprint(string role, byte[] publicKey) =>
        Convert.ToHexStringLower(SigningKeys.Fingerprint(role, publicKey));
}
