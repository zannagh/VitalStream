// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Fido2NetLib;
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
        CeremonyStore ceremonies,
        PasskeyCeremonies passkeys,
        string name,
        TokenPurpose? grant,
        byte[]? grantHash)
    {
        var userId = Guid.NewGuid();
        var options = passkeys.CreationOptions(userId, name);
        var handle = ceremonies.Begin(new RegistrationCeremony(options, userId, name, grant, grantHash));
        return handle is null
            ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
            : Results.Ok(new CeremonyStarted<CredentialCreateOptions>(handle, options));
    }

    private static async Task<IResult> ClaimAsync(
        ClaimStart body,
        CeremonyStore ceremonies,
        PasskeyCeremonies passkeys,
        AccountCreator accounts,
        CancellationToken cancellationToken)
    {
        if (!SecretTokens.IsPlausible(body.SetupToken) || !AccountNames.TryNormalize(body.Name, out var name))
        {
            return Results.BadRequest();
        }

        var hash = SecretTokens.Hash(body.SetupToken);
        if (!await accounts.IsRedeemableAsync(TokenPurpose.Setup, hash, cancellationToken))
        {
            return Results.BadRequest();
        }

        return Start(ceremonies, passkeys, name, TokenPurpose.Setup, hash);
    }

    private static async Task<IResult> FinishAsync(
        HttpContext http,
        RegistrationFinish body,
        CeremonyStore ceremonies,
        PasskeyCeremonies passkeys,
        AccountCreator accounts,
        SessionStore sessions,
        CancellationToken cancellationToken)
    {
        var ceremony = ceremonies.Take<RegistrationCeremony>(body.Ceremony);
        if (ceremony is null || body.Credential is null || !RegistrationGate.Allows(http, ceremony))
        {
            return Results.BadRequest();
        }

        var passkey = await passkeys.VerifyRegistrationAsync(ceremony, body.Credential, cancellationToken);
        if (passkey is null)
        {
            return Results.BadRequest();
        }

        var issued = await accounts.CreateAsync(ceremony, passkey, cancellationToken);
        if (issued is null)
        {
            return Results.BadRequest();
        }

        http.Request.Cookies.TryGetValue(SessionPolicy.CookieName, out var previous);
        await sessions.EndAsync(previous, cancellationToken);
        SessionCookie.Write(http.Response, issued);
        return Results.Ok(new AccountView(ceremony.UserId, ceremony.Name, ceremony.Grant == TokenPurpose.Setup));
    }
}
