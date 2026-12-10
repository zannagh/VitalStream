// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Passphrases;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Web.PhoneSetup;

namespace VitalStream.Web.Identity;

/// <summary>
/// Account setup after the first passkey sign-in: name, the health-data consent, and a passphrase that reaches zxcvbn
/// score 4 or is the generated phrase the server offered. The keys are made in the Argon2id queue and held until the
/// user re-types the recovery code's last group; only then is anything saved. Every answer is <c>no-store</c>, and a
/// refusal never says which rule the input broke beyond a bare status.
/// </summary>
public static class AccountSetupEndpoints
{
    public static void MapAccountSetup(this RouteGroupBuilder account)
    {
        account.MapGet("/setup", ViewOrStateAsync);
        account.MapPost("/setup", StartAsync);
        account.MapPost("/setup/confirm", ConfirmAsync);
    }

    /// <summary>Maps a queue refusal: the account already has a job (429), or the server is busy (503).</summary>
    public static IResult QueueRefusal(HttpContext http, KdfQueueStatus status, KdfQueue queue)
    {
        if (status == KdfQueueStatus.AccountBusy)
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        http.Response.Headers.RetryAfter = ((int)queue.WaitBudget.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>With phone setup on, an account set up under phone keys gets its state (for polling); any other the view.</summary>
    internal static async Task<IResult> ViewOrStateAsync(
        HttpContext http,
        RequestUser user,
        IDbContextFactory<VitalStreamDbContext> contexts,
        PassphraseOffers offers,
        IOptions<PhoneSetupOptions> phoneSetup,
        CancellationToken cancellationToken)
    {
        if (user.UserId is null || !phoneSetup.Value.Enabled)
        {
            return await ViewAsync(http, user, contexts, offers, cancellationToken);
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await PhoneSetupEndpoints.IsPhoneSetupAsync(context, cancellationToken)
            ? await PhoneSetupEndpoints.StateAsync(http, contexts, cancellationToken)
            : await ViewAsync(http, user, contexts, offers, cancellationToken);
    }

    internal static async Task<IResult> ViewAsync(
        HttpContext http,
        RequestUser user,
        IDbContextFactory<VitalStreamDbContext> contexts,
        PassphraseOffers offers,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var account = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        if (account.IdentityPublicKey is not null)
        {
            return Results.Ok(new SetupView(false, account.Name, null, null, null, null));
        }

        var (passphrase, token) = offers.Offer(userId);
        return Results.Ok(new SetupView(true, account.Name, ConsentText.Version, ConsentText.Text, passphrase, token));
    }

    internal static async Task<IResult> StartAsync(
        HttpContext http,
        SetupStart body,
        RequestUser user,
        PassphraseOffers offers,
        KdfQueue queue,
        KdfPolicy kdf,
        InstanceKeys instance,
        PendingSetups pending,
        SetupStartChecks checks,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (user.UserId is not { } userId || user.SessionId is not { } sessionId)
        {
            return Results.Unauthorized();
        }

        if (!body.Consent || body.ConsentVersion != ConsentText.Version || !AccountNames.TryNormalize(body.Name, out var name)
            || !PassphrasePolicy.IsWellFormed(body.Passphrase))
        {
            return Results.BadRequest();
        }

        var (refusal, keyEpoch) = await checks.RefuseAsync(user, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var (status, created) = await queue.RunAsync(
            userId,
            KdfJob.Setup,
            () => Prepare(userId, keyEpoch, name, body, offers, instance, kdf),
            cancellationToken);
        if (status != KdfQueueStatus.Done)
        {
            return QueueRefusal(http, status, queue);
        }

        if (created is not { } made)
        {
            return Results.UnprocessableEntity();
        }

        return pending.TryAdd(sessionId, made.Setup)
            ? Results.Ok(new SetupStarted(made.RecoveryCode))
            : Results.Conflict();
    }

    internal static async Task<IResult> ConfirmAsync(
        HttpContext http,
        SetupConfirm body,
        RequestUser user,
        PendingSetups pending,
        AccountSetupWriter writer,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (user.UserId is not { } userId || user.SessionId is not { } sessionId)
        {
            return Results.Unauthorized();
        }

        var confirmed = pending.Confirm(sessionId, userId, body.LastGroup, out var dropped);
        if (confirmed is null)
        {
            // 410: start again with a new code; 400: try typing the last group again.
            return dropped ? Results.StatusCode(StatusCodes.Status410Gone) : Results.BadRequest();
        }

        using (confirmed.Keys)
        {
            return await writer.SaveAsync(confirmed, cancellationToken) ? Results.NoContent() : Results.Conflict();
        }
    }

    // Runs in the queue: zxcvbn is CPU work on client text too.
    private static (PreparedSetup Setup, string RecoveryCode)? Prepare(
        Guid userId,
        int keyEpoch,
        string name,
        SetupStart body,
        PassphraseOffers offers,
        InstanceKeys instance,
        KdfPolicy kdf)
    {
        var passphrase = body.Passphrase!;
        var accepted = offers.WasOffered(userId, passphrase, body.OfferToken) || PassphrasePolicy.IsStrongEnough(passphrase, name);
        return accepted ? PreparedSetup.Create(userId, keyEpoch, name, ConsentText.Version, passphrase, instance, kdf.Target) : null;
    }
}
