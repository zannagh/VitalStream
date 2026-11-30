// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Fido2NetLib;
using Microsoft.Extensions.Options;
using VitalStream.Authentication;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Entities;

namespace VitalStream.Web.Identity;

/// <summary>
/// Creating an account: a start endpoint per way in (here: claiming the instance with the setup token), and one finish
/// endpoint that verifies the new passkey and redeems whatever the ceremony was started with. Every refusal is a bare 400.
/// </summary>
public static class RegistrationEndpoints
{
    public static void MapRegistration(this RouteGroupBuilder auth)
    {
        auth.MapPost("/claim", ClaimAsync);
        auth.MapPost("/register", FinishAsync);
    }

    /// <summary>Begins a registration ceremony for a new account with the given grant.</summary>
    public static IResult Start(
        HttpContext http,
        CeremonySealer ceremonies,
        PasskeyCeremonies passkeys,
        string name,
        TokenPurpose? grant,
        byte[]? grantHash)
    {
        var userId = Guid.NewGuid();
        var options = passkeys.CreationOptions(userId, name);
        var sealedCeremony = ceremonies.SealRegistration(new RegistrationCeremony(options, userId, name, grant, grantHash));
        CeremonyCookie.Write(http.Response, sealedCeremony);
        return Results.Ok(new CeremonyStarted<CredentialCreateOptions>(sealedCeremony.Handle, options));
    }

    private static async Task<IResult> ClaimAsync(
        HttpContext http,
        ClaimStart body,
        CeremonySealer ceremonies,
        PasskeyCeremonies passkeys,
        AccountCreator accounts,
        CancellationToken cancellationToken)
    {
        if (!SecretTokens.IsPlausible(body.SetupToken) || !AccountNames.TryNormalize(body.Name, out var name))
        {
            return Results.BadRequest();
        }

        var hash = http.RequestServices.GetRequiredService<TokenHashes>().Code(body.SetupToken);
        if (!await accounts.IsRedeemableAsync(TokenPurpose.Setup, hash, cancellationToken))
        {
            return Results.BadRequest();
        }

        return Start(http, ceremonies, passkeys, name, TokenPurpose.Setup, hash);
    }

    private static async Task<IResult> FinishAsync(
        HttpContext http,
        RegistrationFinish body,
        CeremonySealer ceremonies,
        PasskeyCeremonies passkeys,
        AccountCreator accounts,
        SessionStore sessions,
        IOptions<SetupOptions> setup,
        CancellationToken cancellationToken)
    {
        var ceremony = ceremonies.OpenRegistration(body.Ceremony, CeremonyCookie.Read(http.Request));
        CeremonyCookie.Clear(http.Response);
        if (ceremony is null || body.Credential is null || !RegistrationGate.Allows(http, ceremony))
        {
            return Results.BadRequest();
        }

        var passkey = await passkeys.VerifyRegistrationAsync(ceremony, body.Credential, cancellationToken);
        if (passkey is null)
        {
            return Results.BadRequest();
        }

        if (!RegistrationGate.Admits(http, ceremony))
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        var issued = await accounts.CreateAsync(ceremony, passkey, cancellationToken);
        if (issued is null)
        {
            return Results.BadRequest();
        }

        if (ceremony.Grant == TokenPurpose.Setup)
        {
            SetupTokenFile.Delete(Path.GetFullPath(setup.Value.TokenFile));
        }

        http.Request.Cookies.TryGetValue(SessionPolicy.CookieName, out var previous);
        await sessions.EndAsync(previous, cancellationToken);
        SessionCookie.Write(http.Response, issued);
        return Results.Ok(new AccountView(ceremony.UserId, ceremony.Name, ceremony.Grant == TokenPurpose.Setup));
    }
}
