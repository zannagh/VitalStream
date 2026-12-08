// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Fido2NetLib;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Identity;

/// <summary>
/// The owner's passkeys: <c>GET /account/passkeys</c> lists them; adding one (<c>POST /account/passkeys/start</c>, then
/// <c>POST /account/passkeys</c>) and removing one (<c>DELETE /account/passkeys/{id}</c>) need a passkey sign-in at most
/// ten minutes old (403 otherwise). The last working passkey cannot be removed (409). While the account's keys are on its
/// phone, only the phone removes passkeys (403 <c>{"reason":"phone"}</c> here). See docs/phone-keys.md, passkeys.
/// </summary>
public static class PasskeyEndpoints
{
    public static void MapPasskeys(this RouteGroupBuilder account)
    {
        account.MapGet("/passkeys", ListAsync);
        account.MapPost("/passkeys/start", StartAsync);
        account.MapPost("/passkeys", FinishAsync);
        account.MapDelete("/passkeys/{id:guid}", RemoveAsync);
    }

    private static async Task<IResult> ListAsync(RequestUser user, PasskeyManagement passkeys, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        return user.UserId is { } userId ? Results.Ok(await passkeys.ListAsync(userId, cancellationToken)) : Results.Unauthorized();
    }

    private static async Task<IResult> StartAsync(
        RequestUser user, PasskeyManagement passkeys, TimeProvider time, HttpContext http, CancellationToken cancellationToken)
    {
        if (Refusal(user, time) is { } refusal)
        {
            return refusal;
        }

        var (ceremony, options) = await passkeys.StartAddAsync(user.UserId!.Value, cancellationToken);
        CeremonyCookie.Write(http.Response, ceremony);
        return Results.Ok(new CeremonyStarted<CredentialCreateOptions>(ceremony.Handle, options));
    }

    private static async Task<IResult> FinishAsync(
        RegistrationFinish? body,
        RequestUser user,
        PasskeyManagement passkeys,
        CeremonySealer ceremonies,
        TimeProvider time,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var ceremony = ceremonies.OpenAddition(body?.Ceremony, CeremonyCookie.Read(http.Request));
        CeremonyCookie.Clear(http.Response);
        if (Refusal(user, time) is { } refusal)
        {
            return refusal;
        }

        return await passkeys.FinishAddAsync(user.UserId!.Value, ceremony, body?.Credential, cancellationToken)
            ? Results.NoContent()
            : Results.BadRequest();
    }

    private static async Task<IResult> RemoveAsync(
        Guid id, RequestUser user, PasskeyManagement passkeys, TimeProvider time, CancellationToken cancellationToken)
    {
        if (Refusal(user, time) is { } refusal)
        {
            return refusal;
        }

        return await passkeys.RemoveAsync(user.UserId!.Value, id, phone: null, cancellationToken) switch
        {
            PasskeyRemoval.Removed => Results.NoContent(),
            PasskeyRemoval.LastOne => Results.Conflict(),
            PasskeyRemoval.PhoneDecides => Results.Json(new { reason = "phone" }, statusCode: StatusCodes.Status403Forbidden),
            _ => Results.NotFound(),
        };
    }

    private static IResult? Refusal(RequestUser user, TimeProvider time) =>
        user.UserId is null ? Results.Unauthorized()
        : !PasskeyStepUp.IsFresh(user, time.GetUtcNow()) ? Results.StatusCode(StatusCodes.Status403Forbidden)
        : null;
}
