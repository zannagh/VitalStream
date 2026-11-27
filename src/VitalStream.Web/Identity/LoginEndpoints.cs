// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Fido2NetLib;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Identity;

/// <summary>Passkey sign-in. A sign-in always gets a fresh session; the one it came with is ended.</summary>
public static class LoginEndpoints
{
    public static void MapLogin(this RouteGroupBuilder auth)
    {
        auth.MapPost("/login/start", Start);
        auth.MapPost("/login", FinishAsync);
    }

    private static IResult Start(CeremonyStore ceremonies, PasskeyCeremonies passkeys)
    {
        var options = passkeys.LoginOptions();
        var handle = ceremonies.Begin(new LoginCeremony(options));
        return handle is null
            ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
            : Results.Ok(new CeremonyStarted<AssertionOptions>(handle, options));
    }

    private static async Task<IResult> FinishAsync(
        HttpContext http,
        LoginFinish body,
        CeremonyStore ceremonies,
        PasskeyCeremonies passkeys,
        SessionStore sessions,
        CancellationToken cancellationToken)
    {
        var ceremony = ceremonies.Take<LoginCeremony>(body.Ceremony);
        if (ceremony is null || body.Credential is null)
        {
            return Results.BadRequest();
        }

        var userId = await passkeys.VerifyLoginAsync(ceremony, body.Credential, cancellationToken);
        if (userId is null)
        {
            return Results.BadRequest();
        }

        http.Request.Cookies.TryGetValue(SessionPolicy.CookieName, out var previous);
        var issued = await sessions.RotateAsync(userId.Value, previous, cancellationToken);
        SessionCookie.Write(http.Response, issued);
        return Results.NoContent();
    }
}
