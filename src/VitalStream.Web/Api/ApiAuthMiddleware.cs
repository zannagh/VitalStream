// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Authentication.Credentials;
using VitalStream.Web.Hosting;
using VitalStream.Web.Limits;
using VitalStream.Web.Security;

namespace VitalStream.Web.Api;

/// <summary>
/// Authenticates every <c>/api</c> request before its body is read or bound: a declared body above the limit gets 413,
/// a missing or wrong credential 401, and only then does the endpoint run. The credential is always checked first (one
/// lookup by id and an HKDF), so a correct one is never refused for someone else's failures. Failures are charged
/// afterwards: for an existing credential per client address and credential, otherwise per client address; past the
/// limit the answer is 429. Accepted requests count against the credential's own per-minute budget. The presented
/// secret is zeroed when the request ends.
/// </summary>
public sealed class ApiAuthMiddleware(RequestDelegate next, IdentityLimiters limiters)
{
    public async Task InvokeAsync(HttpContext http, CredentialAuthenticator authenticator, CredentialUsage usage, ApiCaller caller)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!RequestBodyLimit.TryApply(http, ApiPaths.BodyLimit))
        {
            http.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }

        var client = ClientKey.For(http.Connection.RemoteIpAddress);
        if (!ApiCredentialToken.TryParse(BearerToken.Read(http.Request), out var credentialId, out var secret))
        {
            http.Response.StatusCode = Unauthorized(http, limiters.UnknownCredentials.TryAcquire(client));
            return;
        }

        try
        {
            var result = await authenticator.AuthenticateAsync(credentialId, secret, http.RequestAborted);
            if (Refusal(http, result, client) is { } status)
            {
                http.Response.StatusCode = status;
                return;
            }

            await usage.RecordAsync(result.Credential!, CredentialNetwork.Of(http.Connection.RemoteIpAddress), http.RequestAborted);
            caller.Set(result.Credential!, secret);
            await next(http);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    private static int Unauthorized(HttpContext http, bool withinLimit)
    {
        http.Response.Headers.WWWAuthenticate = "Bearer";
        return withinLimit ? StatusCodes.Status401Unauthorized : StatusCodes.Status429TooManyRequests;
    }

    // Null when the request may go on.
    private int? Refusal(HttpContext http, CredentialAuthResult result, IReadOnlyList<string> client)
    {
        switch (result.Outcome)
        {
            case CredentialAuthOutcome.Accepted:
                return limiters.CredentialRequests.TryAcquire(IdentityLimiters.CredentialKey(result.Credential!.Id))
                    ? null
                    : StatusCodes.Status429TooManyRequests;
            case CredentialAuthOutcome.Refused:
                return Unauthorized(http, limiters.CredentialFailures.TryAcquire(IdentityLimiters.CredentialAtClientKey(result.Credential!.Id, client)));
            default:
                return Unauthorized(http, limiters.UnknownCredentials.TryAcquire(client));
        }
    }
}
