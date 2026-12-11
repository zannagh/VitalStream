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
/// anyone may start one, within a per-client limit on starts and an instance-wide cap on finished sign-ups. Invited
/// sign-ups and the owner's invites never draw from either. The ceremony finishes at <c>/auth/register</c>.
/// </summary>
public static class SignUpEndpoints
{
    public static void MapSignUp(this RouteGroupBuilder auth)
    {
        auth.MapPost("/invites", CreateInviteAsync);
        auth.MapPost("/signup", StartAsync);
    }

    internal static async Task<IResult> CreateInviteAsync(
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
        if (!await context.Users.AnyAsync(u => u.IsOwner && u.AccountState == AccountState.Ready, cancellationToken))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return Results.Ok(await invites.CreateAsync(userId, cancellationToken));
    }

    private static async Task<IResult> StartAsync(
        HttpContext http,
        SignUpStart body,
        IOptions<SignUpOptions> signUp,
        IdentityLimiters limiters,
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

            // Only uninvited starts draw from the per-client sign-up budget; the instance-wide cap is charged at finish.
            return limiters.SignUps.TryAcquire(ClientKey.For(http.Connection.RemoteIpAddress))
                ? RegistrationEndpoints.Start(http, ceremonies, passkeys, name, grant: null, grantHash: null)
                : Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        if (!SecretTokens.IsPlausible(body.InviteCode))
        {
            return Results.BadRequest();
        }

        var hash = http.RequestServices.GetRequiredService<TokenHashes>().Code(body.InviteCode);
        return await accounts.IsRedeemableAsync(TokenPurpose.Invite, hash, cancellationToken)
            ? RegistrationEndpoints.Start(http, ceremonies, passkeys, name, TokenPurpose.Invite, hash)
            : Results.BadRequest();
    }
}
