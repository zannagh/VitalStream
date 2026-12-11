// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Configuration;
using VitalStream.Web.Hosting;
using VitalStream.Web.Identity;

namespace VitalStream.Web.PhoneSetup;

/// <summary>
/// Setup under phone keys on the web (docs/phone-keys.md): <c>POST /account/setup/consent</c> records the health-data
/// consent, <c>POST /account/setup/qr</c> mints a setup code for the QR (a passkey sign-in at most 10 minutes old, an
/// account that waits for its phone and has consented), and <c>GET /account/setup</c> answers with
/// <see cref="StateAsync"/> for the page to poll. Setup under phone keys is the only setup: a new account never gets a
/// passphrase.
/// </summary>
public static class PhoneSetupEndpoints
{
    public static void MapPhoneSetup(this RouteGroupBuilder account)
    {
        account.MapGet("/setup", ViewAsync);
        account.MapPost("/setup/qr", QrAsync);
        account.MapPost("/setup/consent", ConsentAsync);
    }

    /// <summary>Whether the signed-in account is one setup under phone keys is for: phone keys, and no server-made keys.</summary>
    public static Task<bool> IsPhoneSetupAsync(VitalStreamDbContext context, CancellationToken cancellationToken) =>
        context.Users.AnyAsync(u => u.KeyAuthority == KeyAuthority.Phone && u.IdentityPublicKey == null, cancellationToken);

    /// <summary><see cref="StateAsync"/> for a signed-in account; 401 without one.</summary>
    internal static async Task<IResult> ViewAsync(
        HttpContext http,
        RequestUser user,
        IDbContextFactory<VitalStreamDbContext> contexts,
        IOptions<ConsentOptions> consent,
        CancellationToken cancellationToken)
    {
        if (user.UserId is null)
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Unauthorized();
        }

        return await StateAsync(http, contexts, consent.Value, cancellationToken);
    }

    /// <summary>The account's setup state, the consent to give, and the phone that enrolled (model and time), if any.</summary>
    internal static async Task<IResult> StateAsync(
        HttpContext http,
        IDbContextFactory<VitalStreamDbContext> contexts,
        ConsentOptions consent,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var account = await context.Users.AsNoTracking().Select(u => new { u.AccountState, u.ConsentVersion }).SingleAsync(cancellationToken);
        var phone = await context.Devices.AsNoTracking()
            .Where(d => d.RevokedAt == null)
            .OrderByDescending(d => d.CreatedAt)
            .Select(d => new { d.Model, d.CreatedAt })
            .FirstOrDefaultAsync(cancellationToken);
        return Results.Ok(new PhoneSetupStateView(
            StateName(account.AccountState),
            account.ConsentVersion == ConsentText.Version,
            ConsentText.Version,
            ConsentText.Text(consent),
            phone?.Model,
            phone?.CreatedAt));
    }

    /// <summary>
    /// Records the current consent. An account in setup may give it at any time; a ready one only when it agreed to an
    /// older version (or none), so a new wording is asked for again without holding anything up meanwhile.
    /// </summary>
    internal static async Task<IResult> ConsentAsync(
        SetupConsent body,
        RequestUser user,
        IDbContextFactory<VitalStreamDbContext> contexts,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (user.UserId is null)
        {
            return Results.Unauthorized();
        }

        if (!body.Consent || body.ConsentVersion != ConsentText.Version)
        {
            return Results.BadRequest();
        }

        var now = time.GetUtcNow();
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var recorded = await context.Users
            .Where(u => u.KeyAuthority == KeyAuthority.Phone
                && (u.AccountState != AccountState.Ready || u.ConsentVersion != ConsentText.Version))
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.ConsentVersion, ConsentText.Version).SetProperty(x => x.ConsentedAt, now), cancellationToken);
        return recorded == 1 ? Results.NoContent() : Results.Conflict();
    }

    internal static async Task<IResult> QrAsync(
        RequestUser user,
        PhoneSetupCodes codes,
        InstanceKeys instance,
        IOptions<HostingOptions> hosting,
        TimeProvider time,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        if (!PasskeyStepUp.IsFresh(user, time.GetUtcNow()))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!WebOrigin.TryNormalize(hosting.Value.PublicOrigin, out var server)
            || await codes.IssueAsync(userId, ConsentText.Version, cancellationToken) is not { } issued)
        {
            return Results.Conflict();
        }

        var fingerprint = SigningKeys.Fingerprint(SigningKeys.QueueSigningRole, instance.QueueSigningPublicKey);
        return Results.Ok(new SetupQrView(SetupQr.Text(server, userId, issued.Code, fingerprint), issued.ExpiresAt));
    }

    private static string StateName(AccountState state) => state switch
    {
        AccountState.AwaitingPhone => "awaiting_phone",
        AccountState.PhonePaired => "phone_paired",
        _ => "ready",
    };
}
