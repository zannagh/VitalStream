// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Finishes a verified round trip: signs in to the linked account, or links the Apple account to the account that
/// started it. An Apple user identifier that is not linked signs in nowhere and creates nothing.
/// </summary>
public sealed class AppleSignIn(
    AppleTokenClient tokens,
    AppleTokenValidator validator,
    AppleAccounts accounts,
    SessionStore sessions,
    AppleAppNonces appNonces,
    AppleRefreshTokens refreshTokens,
    IOptions<AppleSecrets> secrets,
    IOptions<AppleOptions> options)
{
    /// <summary>The web callback: exchanges the code and checks the identity token against the Services ID and the flow's nonce.</summary>
    public async Task<AppleResult> CompleteWebAsync(AppleFlow flow, string code, string redirectUri, CancellationToken cancellationToken)
    {
        var exchanged = await tokens.ExchangeAsync(code, redirectUri, cancellationToken);
        var identity = await validator.ValidateIdentityAsync(exchanged.IdToken, secrets.Value.ServicesId!, AppleFlowSealer.NonceFor(flow.Nonce), cancellationToken);
        if (identity is null)
        {
            return new AppleResult(AppleOutcome.Refused);
        }

        var result = flow.Intent == AppleIntent.Link
            ? await LinkAsync(flow, identity, cancellationToken)
            : await SignInAsync(identity, flow.PreviousSessionHash, cancellationToken);
        if (exchanged.RefreshToken is { } refreshToken && result.Outcome is AppleOutcome.Linked or AppleOutcome.SignedIn)
        {
            await KeepRefreshTokenAsync(identity, refreshToken, cancellationToken);
        }

        return result;
    }

    /// <summary>The app: checks the identity token against the bundle id and the nonce it was issued, then uses the nonce up.</summary>
    public async Task<AppleResult> CompleteAppAsync(string? idToken, AppleAppNonce nonce, byte[]? previousSessionHash, CancellationToken cancellationToken)
    {
        var identity = await validator.ValidateIdentityAsync(idToken, options.Value.AppBundleId, nonce.Nonce, cancellationToken);
        return identity is null || !appNonces.TrySpend(nonce)
            ? new AppleResult(AppleOutcome.Refused)
            : await SignInAsync(identity, previousSessionHash, cancellationToken);
    }

    private async Task<AppleResult> SignInAsync(AppleIdentity identity, byte[]? previousSessionHash, CancellationToken cancellationToken)
    {
        if (await accounts.FindUserAsync(identity.Subject, cancellationToken) is not { } userId)
        {
            return new AppleResult(AppleOutcome.NotLinked);
        }

        // As at a passkey sign-in: a fresh session, and the one the browser came with is ended.
        await sessions.EndHashAsync(previousSessionHash, cancellationToken);
        var issued = await sessions.RotateAsync(userId, presentedToken: null, SignInMethod.Apple, null, cancellationToken);
        return new AppleResult(AppleOutcome.SignedIn, issued);
    }

    // Only for the verified link of that very Apple user, so the token is bound to the link it belongs to.
    private async Task KeepRefreshTokenAsync(AppleIdentity identity, string refreshToken, CancellationToken cancellationToken)
    {
        if (await accounts.FindVerifiedLinkAsync(identity.Subject, cancellationToken) is { } link)
        {
            refreshTokens.Keep(link, refreshToken);
        }
    }

    private async Task<AppleResult> LinkAsync(AppleFlow flow, AppleIdentity identity, CancellationToken cancellationToken)
    {
        if (flow.UserId is not { } userId || flow.SessionHash is null || !await sessions.IsLiveAsync(userId, flow.SessionHash, cancellationToken))
        {
            return new AppleResult(AppleOutcome.Refused);
        }

        var linked = await accounts.LinkAsync(userId, identity, cancellationToken);
        return new AppleResult(linked is AppleLinkOutcome.Linked or AppleLinkOutcome.AlreadyLinked ? AppleOutcome.Linked : AppleOutcome.LinkRefused);
    }
}
