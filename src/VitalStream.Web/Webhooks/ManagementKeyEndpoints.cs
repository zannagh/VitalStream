// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Sessions;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Web.Credentials;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Webhooks;

/// <summary>
/// Management keys, made and listed from a web session only. Making one needs the owner's step-up; they are revoked like
/// API credentials (<c>/account/credentials/{id}/revoke</c>), as leaked together with every webhook they made. On a
/// phone-keyed account a key holds no group keys and needs no approval; each webhook it makes waits for the phone's.
/// </summary>
public static class ManagementKeyEndpoints
{
    public static void MapManagementKeys(this RouteGroupBuilder account)
    {
        account.MapGet("/management-keys", ListAsync);
        account.MapPost("/management-keys", CreateAsync).RequireOwnerStepUp();
    }

    internal static async Task<IResult> ListAsync(
        RequestUser user, IDbContextFactory<VitalStreamDbContext> contexts, CredentialGuard guard, TimeProvider time, CancellationToken cancellationToken)
    {
        if (user.UserId is null)
        {
            return Results.Unauthorized();
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var epoch = await context.Users.Select(u => u.KeyEpoch).SingleAsync(cancellationToken);
        await DamagedRows.MarkAsync(context, user.UserId.Value, cancellationToken);
        var rows = await context.ApiCredentials.AsNoTracking().OrderByDescending(c => c.CreatedAt).ToListAsync(cancellationToken);
        return Results.Ok(rows
            .Where(c => CredentialScopes.IsManagement(c.Scopes))
            .Select(c => new ManagementKeyView(c.Id, c.Name, [.. c.Scopes.Where(s => s is not null)], State(c, guard, epoch, time.GetUtcNow()), c.CreatedAt, c.ExpiresAt, c.LastUsedAt))
            .ToList());
    }

    internal static async Task<IResult> CreateAsync(
        HttpContext http,
        ManagementKeyRequest? body,
        RequestUser user,
        CredentialIssuer issuer,
        PhoneCredentialIssuer phoneIssuer,
        PhoneKeyedAccount phoneKeyed,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var hours = body?.ExpiresInHours ?? ManagementKeyRequest.DefaultHours;
        if (body is null || !AccountNames.TryNormalize(body.Name, out var name) || hours is < 1 or > ManagementKeyRequest.MaxHours
            || body.Scopes() is not { } scopes || !ClientPublicKey.TryParse(body.PublicKey, out var publicKey))
        {
            return Results.BadRequest();
        }

        var lifetime = TimeSpan.FromHours(hours);
        var (outcome, issued) = await phoneKeyed.IsAsync(cancellationToken)
            ? await phoneIssuer.CreateManagementAsync(user.UserId!.Value, name, scopes, publicKey, lifetime, cancellationToken)
            : await issuer.CreateManagementAsync(user.UserId!.Value, user.SessionId!.Value, name, scopes, publicKey, lifetime, cancellationToken);

        // The key itself never waits for the phone; the webhooks it makes do.
        return outcome == CreateOutcome.Created
            ? Results.Ok(new CreatedCredentialView(issued!.Id, issued.Token, issued.ExpiresAt, AwaitsPhone: false))
            : Results.Conflict();
    }

    private static string State(ApiCredential credential, CredentialGuard guard, int epoch, DateTimeOffset now) => credential switch
    {
        _ when !guard.IsAuthentic(credential) => "tampered",
        _ when guard.Check(credential) == KeyStanding.Ended => "revoked",
        _ when !guard.IsAnchorReadable => "stopped",
        _ when credential.KeyEpoch != epoch => "stopped",
        _ when credential.ExpiresAt <= now => "expired",
        _ => "active",
    };
}
