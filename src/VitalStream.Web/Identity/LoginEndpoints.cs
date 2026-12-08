// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Fido2NetLib;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Entities;

namespace VitalStream.Web.Identity;

/// <summary>Passkey sign-in. A sign-in always gets a fresh session; the one it came with is ended.</summary>
public static class LoginEndpoints
{
    public static void MapLogin(this RouteGroupBuilder auth)
    {
        auth.MapPost("/login/start", Start);
        auth.MapPost("/login", FinishAsync);
    }

    private static IResult Start(HttpContext http, CeremonySealer ceremonies, PasskeyCeremonies passkeys)
    {
        var options = passkeys.LoginOptions();
        var sealedCeremony = ceremonies.SealLogin(new LoginCeremony(options));
        CeremonyCookie.Write(http.Response, sealedCeremony);
        return Results.Ok(new CeremonyStarted<AssertionOptions>(sealedCeremony.Handle, options));
    }

    private static async Task<IResult> FinishAsync(
        HttpContext http,
        LoginFinish body,
        CeremonySealer ceremonies,
        PasskeyCeremonies passkeys,
        SessionStore sessions,
        CancellationToken cancellationToken)
    {
        var ceremony = ceremonies.OpenLogin(body.Ceremony, CeremonyCookie.Read(http.Request));
        CeremonyCookie.Clear(http.Response);
        if (ceremony is null || body.Credential is null)
        {
            return Results.BadRequest();
        }

        var signIn = await passkeys.VerifyLoginAsync(ceremony, body.Credential, cancellationToken);
        if (signIn is null)
        {
            return Results.BadRequest();
        }

        http.Request.Cookies.TryGetValue(SessionPolicy.CookieName, out var previous);
        var issued = await sessions.RotateAsync(signIn.UserId, previous, SignInMethod.Passkey, signIn.PasskeyId, cancellationToken);
        SessionCookie.Write(http.Response, issued);
        return Results.NoContent();
    }
}
