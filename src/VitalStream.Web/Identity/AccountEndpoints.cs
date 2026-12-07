// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;

namespace VitalStream.Web.Identity;

/// <summary>
/// The signed-in account, its sessions and sign-out. Everything is read through contexts bound to the session's user, so another
/// account's rows are invisible: an id that belongs to someone else is simply not found.
/// </summary>
public static class AccountEndpoints
{
    public static void MapAccount(this RouteGroupBuilder auth)
    {
        auth.MapGet("/me", MeAsync);
        auth.MapGet("/sessions", ListSessionsAsync);
        auth.MapDelete("/sessions/{id:guid}", RevokeSessionAsync);
        auth.MapPost("/logout", LogoutAsync);
    }

    internal static async Task<IResult> LogoutAsync(
        HttpContext http,
        RequestUser user,
        SessionStore sessions,
        PendingSetups setups,
        PendingRotations rotations,
        KeyVault vault,
        CancellationToken cancellationToken)
    {
        // The session row goes first, then its keys: a key change of this session that stores keys meanwhile either
        // stored them before the lock (which removes them) or finds its session gone afterwards and locks it itself.
        http.Request.Cookies.TryGetValue(SessionPolicy.CookieName, out var current);
        await sessions.EndAsync(current, cancellationToken);
        if (user.SessionId is { } sessionId)
        {
            setups.DropSession(sessionId);
            rotations.DropSession(sessionId);
            vault.Lock(sessionId);
        }

        SessionCookie.Clear(http.Response);
        return Results.NoContent();
    }

    internal static async Task<IResult> ListSessionsAsync(
        RequestUser user,
        SessionStore sessions,
        CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        var live = await sessions.ListAsync(userId, cancellationToken);
        return Results.Ok(live.Select(s => new SessionView(s.Id, s.CreatedAt, s.LastSeenAt, s.ExpiresAt, s.Id == user.SessionId)));
    }

    internal static async Task<IResult> RevokeSessionAsync(
        Guid id,
        HttpContext http,
        RequestUser user,
        SessionStore sessions,
        PendingSetups setups,
        PendingRotations rotations,
        KeyVault vault,
        CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        if (!await sessions.RevokeAsync(userId, id, cancellationToken))
        {
            return Results.NotFound();
        }

        setups.DropSession(id);
        rotations.DropSession(id);
        vault.Lock(id);

        if (id == user.SessionId)
        {
            SessionCookie.Clear(http.Response);
        }

        return Results.NoContent();
    }

    private static async Task<IResult> MeAsync(
        RequestUser user,
        IDbContextFactory<VitalStreamDbContext> contexts,
        IOptions<PhoneMoveOptions> moves,
        CancellationToken cancellationToken)
    {
        if (user.UserId is null)
        {
            return Results.Unauthorized();
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var account = await context.Users.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return account is null
            ? Results.Unauthorized()
            : Results.Ok(new AccountView(account.Id, account.Name, account.IsOwner, moves.Value.Allows(account.Id)));
    }
}
