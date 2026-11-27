// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitalStream.Authentication;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Web.Configuration;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Identity;

/// <summary>
/// Invites and sign-up. With public sign-up off (the default) an account needs an invite from the owner; with it on,
/// anyone may start one, within a per-client and an instance-wide limit. The ceremony finishes at <c>/auth/register</c>.
/// </summary>
public static class SignUpEndpoints
{
    public static void MapSignUp(this RouteGroupBuilder auth, IdentityLimiters limiters)
    {
        auth.MapPost("/invites", CreateInviteAsync);
        auth.MapPost("/signup", StartAsync).AddEndpointFilter(new ClientBudgetFilter(limiters.SignUps, exemptSignedInReads: false));
    }

    private static async Task<IResult> CreateInviteAsync(
        RequestUser user,
        IDbContextFactory<VitalStreamDbContext> contexts,
        Invites invites,
        CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (!await context.Users.AnyAsync(u => u.IsOwner, cancellationToken))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return Results.Ok(await invites.CreateAsync(userId, cancellationToken));
    }

    private static async Task<IResult> StartAsync(
        HttpContext http,
        SignUpStart body,
        IOptions<SignUpOptions> signUp,
        OpenSignUpLimiter openLimiter,
        CeremonySealer ceremonies,
        PasskeyCeremonies passkeys,
        AccountCreator accounts,
        CancellationToken cancellationToken)
    {
        if (!AccountNames.TryNormalize(body.Name, out var name))
        {
            return Results.BadRequest();
        }

        if (body.InviteCode is null)
        {
            if (!signUp.Value.PublicEnabled)
            {
                return Results.BadRequest();
            }

            using var lease = openLimiter.Limiter.AttemptAcquire();
            return lease.IsAcquired
                ? RegistrationEndpoints.Start(http, ceremonies, passkeys, name, grant: null, grantHash: null)
                : Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        if (!SecretTokens.IsPlausible(body.InviteCode))
        {
            return Results.BadRequest();
        }

        var hash = SecretTokens.Hash(body.InviteCode);
        return await accounts.IsRedeemableAsync(TokenPurpose.Invite, hash, cancellationToken)
            ? RegistrationEndpoints.Start(http, ceremonies, passkeys, name, TokenPurpose.Invite, hash)
            : Results.BadRequest();
    }
}
