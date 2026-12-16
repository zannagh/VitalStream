// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Credentials;

/// <summary>
/// API credentials, managed from a web session only (the API cannot reach these). Listing needs a sign-in. Creating
/// needs the owner's step-up; the credential waits for the phone's approval (<see cref="PhoneCredentialIssuer"/>), and
/// an account whose phone does not hold the keys gets none. Revoking needs a sign-in, so a credential can be stopped at
/// once; revoking it as leaked needs the step-up too. Every lookup goes through a context bound to the session's
/// account: another account's credential is simply not found.
/// </summary>
public static class CredentialEndpoints
{
    public static void MapCredentials(this RouteGroupBuilder account)
    {
        account.MapGet("/credentials", ListAsync);
        account.MapPost("/credentials", CreateAsync).RequireOwnerStepUp();
        account.MapPost("/credentials/{id:guid}/revoke", RevokeAsync);
    }

    internal static async Task<IResult> ListAsync(
        RequestUser user,
        IDbContextFactory<VitalStreamDbContext> contexts,
        CredentialIntegrity integrity,
        CancellationToken cancellationToken)
    {
        if (user.UserId is null)
        {
            return Results.Unauthorized();
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var epoch = await context.Users.Select(u => u.KeyEpoch).SingleAsync(cancellationToken);
        await DamagedRows.MarkAsync(context, user.UserId.Value, cancellationToken);
        var stored = await context.ApiCredentials.AsNoTracking().OrderByDescending(c => c.CreatedAt).ToListAsync(cancellationToken);
        var rows = stored.Where(c => !CredentialScopes.IsHook(c.Scopes) && !CredentialScopes.IsManagement(c.Scopes)).Select(c => new CredentialView(
            c.Id,
            c.Name,
            [.. c.Scopes.Where(s => s is not null)],
            c.CreatedAt,
            c.ExpiresAt,
            c.LastUsedAt,
            c.KnownNetworks,
            c.RevokedAt,
            c.RevokedForCause,
            c.RevokedAt == null && c.KeyEpoch != epoch,
            c.RevokedAt == null && !integrity.Verify(c),
            c.PausedAt,
            CredentialView.NameOf(c.PauseReason))).ToList();
        return Results.Ok(rows);
    }

    internal static async Task<IResult> CreateAsync(
        HttpContext http,
        CredentialRequest? body,
        RequestUser user,
        PhoneCredentialIssuer issuer,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var days = body?.ExpiresInDays ?? CredentialPolicy.DefaultLifetimeDays;
        if (body is null || !AccountNames.TryNormalize(body.Name, out var name) || days is < 1 or > CredentialPolicy.MaxLifetimeDays
            || CredentialScopes.From(body) is not { } scopes)
        {
            return Results.BadRequest();
        }

        var (valid, publicKey) = Key(body, scopes);
        if (!valid)
        {
            return Results.BadRequest();
        }

        // The issuer checks under the account lock that the phone holds the keys; NotForPhone otherwise.
        var (outcome, issued) = await issuer.CreateAsync(user.UserId!.Value, name, scopes, publicKey ?? [], days, cancellationToken);
        return outcome switch
        {
            CreateOutcome.Created => Results.Ok(new CreatedCredentialView(issued!.Id, issued.Token, issued.ExpiresAt, AwaitsPhone: true)),
            CreateOutcome.NotForPhone => PhoneKeysRefusal.Result(),
            _ => Results.Conflict(),
        };
    }

    internal static async Task<IResult> RevokeAsync(
        Guid id,
        RevokeRequest? body,
        RequestUser user,
        CredentialRevocation revocation,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId || user.SessionId is null)
        {
            return Results.Unauthorized();
        }

        var leaked = body?.Reason == RevokeRequest.Leaked;
        if (!leaked && body?.Reason != RevokeRequest.Routine)
        {
            return Results.BadRequest();
        }

        if (leaked && OwnerStepUpFilter.Refusal(user, time) is { } refusal)
        {
            return refusal;
        }

        // A leaked management key ends with every webhook it made; a leak that needs new group keys is the phone's
        // (409 phone_keys).
        return Answer(leaked
            ? await revocation.RevokeLeakedManagerAsync(userId, id, cancellationToken)
            : await revocation.RevokeAsync(userId, id, cancellationToken));
    }

    private static IResult Answer(RevokeOutcome outcome) => outcome switch
    {
        RevokeOutcome.Revoked => Results.NoContent(),
        RevokeOutcome.NotFound => Results.NotFound(),
        RevokeOutcome.PhoneKeys => PhoneKeysRefusal.Result(),
        _ => Results.Conflict(),
    };

    // Reading needs a public key to seal to. A key that only writes has nothing to seal, but it brings the signing key it
    // signs each write with.
    private static (bool Valid, byte[]? Key) Key(CredentialRequest body, string[] scopes)
    {
        if (CredentialScopes.ReadGroups(scopes).Count > 0)
        {
            var parsed = ClientPublicKey.TryParse(body.PublicKey, out var publicKey);
            return (parsed && string.IsNullOrEmpty(body.SigningKey), publicKey);
        }

        if (!string.IsNullOrEmpty(body.PublicKey))
        {
            return (false, null);
        }

        return !string.IsNullOrEmpty(body.SigningKey)
            ? (ClientSigningKey.TryParse(body.SigningKey, out var signingKey), signingKey)
            : (string.IsNullOrEmpty(body.SigningKey), null);
    }
}
