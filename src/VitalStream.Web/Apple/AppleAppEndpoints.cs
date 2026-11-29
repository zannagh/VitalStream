// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Apple;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Apple;

/// <summary>
/// Sign in with Apple from the iOS app. The app gets a nonce, sets it on its native Apple request, and posts the
/// identity token with the nonce's handle. The token's audience must be the bundle id. Only an Apple account already
/// linked signs in; there is no code exchange on this path. Like every state change, these requests must carry the
/// instance's Origin.
/// </summary>
public static class AppleAppEndpoints
{
    public static void MapAppleApp(this RouteGroupBuilder apple)
    {
        apple.MapPost("/app/nonce", Nonce);
        apple.MapPost("/app", SignInAsync);
    }

    private static IResult Nonce(AppleAppNonces nonces)
    {
        var (nonce, handle) = nonces.Issue();
        return Results.Ok(new AppleAppNonceView(nonce, handle));
    }

    private static async Task<IResult> SignInAsync(
        HttpContext http,
        AppleAppSignInRequest body,
        AppleAppNonces nonces,
        AppleSignIn signIn,
        CancellationToken cancellationToken)
    {
        if (nonces.Redeem(body.Handle) is not { } nonce)
        {
            return Results.BadRequest();
        }

        var result = await signIn.CompleteAppAsync(body.IdentityToken, nonce, AppleWeb.SessionHash(http.Request), cancellationToken);
        if (result.Session is not { } issued)
        {
            return result.Outcome == AppleOutcome.NotLinked ? Results.StatusCode(StatusCodes.Status403Forbidden) : Results.BadRequest();
        }

        SessionCookie.Write(http.Response, issued);
        return Results.NoContent();
    }
}
