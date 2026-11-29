// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Apple;
using VitalStream.Authentication.Sessions;
using VitalStream.Web.Hosting;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Apple;

/// <summary>
/// Sign in with Apple on the web, under <c>/auth/apple</c>. Mapped only when enabled. Starting a sign-in needs nothing;
/// linking Apple to the signed-in account needs a POST with an antiforgery token and a recent passphrase (step-up), and
/// the link is bound to the state, this provider and the starting session.
/// </summary>
public static class AppleEndpoints
{
    public static void MapApple(this RouteGroupBuilder auth, IServiceProvider services)
    {
        auth.MapGet("/antiforgery", Antiforgery);
        if (!services.GetRequiredService<IOptions<AppleOptions>>().Value.Enabled)
        {
            return;
        }

        var apple = auth.MapGroup("/apple");
        apple.MapGet(string.Empty, StatusAsync);
        apple.MapPost("/start", StartSignIn);
        apple.MapPost("/link/start", StartLinkAsync).AddEndpointFilter<RecentPassphraseFilter>();
        apple.MapAppleCallbacks();
        apple.MapAppleApp();
    }

    private static IResult Antiforgery(HttpContext http, IAntiforgery antiforgery, IOptions<AntiforgeryOptions> options)
    {
        var tokens = antiforgery.GetAndStoreTokens(http);
        return Results.Ok(new AntiforgeryView(tokens.RequestToken!, options.Value.HeaderName!));
    }

    private static async Task<IResult> StatusAsync(RequestUser user, AppleAccounts accounts, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        var linked = await accounts.ForUserAsync(userId, cancellationToken);
        return Results.Ok(new AppleStatusView(linked is not null, linked?.Email, linked?.IsPrivateEmail ?? false, linked?.LinkedAt));
    }

    private static IResult StartSignIn(
        HttpContext http,
        AppleFlowSealer sealer,
        IOptions<AppleSecrets> secrets,
        IOptions<HostingOptions> hosting)
    {
        // The session cookie cannot be seen at the cross-site callback, so its hash travels in the sealed state.
        var (flow, sealedFlow) = sealer.Start(AppleIntent.SignIn, userId: null, sessionHash: null, AppleWeb.SessionHash(http.Request));
        return Started(http, flow, sealedFlow, secrets.Value, hosting.Value);
    }

    private static async Task<IResult> StartLinkAsync(
        HttpContext http,
        RequestUser user,
        IAntiforgery antiforgery,
        AppleFlowSealer sealer,
        IOptions<AppleSecrets> secrets,
        IOptions<HostingOptions> hosting)
    {
        if (!await antiforgery.IsRequestValidAsync(http))
        {
            return Results.BadRequest();
        }

        var sessionHash = AppleWeb.SessionHash(http.Request);
        if (user.UserId is not { } userId || sessionHash is null)
        {
            return Results.Unauthorized();
        }

        var (flow, sealedFlow) = sealer.Start(AppleIntent.Link, userId, sessionHash, previousSessionHash: null);
        return Started(http, flow, sealedFlow, secrets.Value, hosting.Value);
    }

    private static IResult Started(HttpContext http, AppleFlow flow, string sealedFlow, AppleSecrets secrets, HostingOptions hosting)
    {
        if (AppleWeb.RedirectUri(hosting) is not { } redirectUri)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        AppleFlowCookie.Write(http.Response, sealedFlow);
        return Results.Ok(new AppleStarted(AppleWeb.AuthorizeUrl(secrets.ServicesId!, redirectUri, flow)));
    }
}
