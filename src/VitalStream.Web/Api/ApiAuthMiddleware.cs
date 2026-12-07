// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Webhooks;
using VitalStream.Web.Hosting;
using VitalStream.Web.Limits;
using VitalStream.Web.Security;

namespace VitalStream.Web.Api;

/// <summary>
/// Authenticates every <c>/api</c> request before its body is read or bound: a declared body above the limit gets 413,
/// a missing or wrong credential 401, and only then does the endpoint run. The credential is always checked first (one
/// lookup by id and an HKDF), so a correct one is never refused for someone else's wrong secrets. Failures are charged
/// afterwards: for an existing credential per client address and credential, otherwise per client address; past the
/// limit the answer is 429. An address that has used up its budget for unknown credentials gets 429 before any lookup,
/// so it cannot turn random ids into database reads (a correct credential from that address waits for the window too).
/// Accepted requests count against the credential's own per-minute budget, and the groups the secret actually opens
/// are worked out once for the request. The presented secret is zeroed when the request ends.
/// </summary>
public sealed class ApiAuthMiddleware(RequestDelegate next, IdentityLimiters limiters, UnreadableKeyLog unreadable)
{
    public async Task InvokeAsync(HttpContext http, CredentialAuthenticator authenticator, CredentialUsage usage, CredentialKeyring keyring, ApiCaller caller)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!RequestBodyLimit.TryApply(http, ApiPaths.BodyLimit))
        {
            http.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }

        var client = ClientKey.For(http.Connection.RemoteIpAddress);
        if (!limiters.UnknownCredentials.HasPermit(client))
        {
            http.Response.StatusCode = Unauthorized(http, withinLimit: false);
            return;
        }

        var management = ApiPaths.IsManagement(http.Request.Path);
        var token = BearerToken.Read(http.Request);
        if (!(management ? ManagementToken.TryParse(token, out var credentialId, out var secret) : ApiCredentialToken.TryParse(token, out credentialId, out secret)))
        {
            http.Response.StatusCode = Unauthorized(http, limiters.UnknownCredentials.TryAcquire(client));
            return;
        }

        try
        {
            var result = await authenticator.AuthenticateAsync(credentialId, secret, management, http.RequestAborted);
            if (Refusal(http, result, credentialId, client) is { } status)
            {
                http.Response.StatusCode = status;
                return;
            }

            if (!await usage.RecordAsync(result.Credential!, CredentialNetwork.Of(http.Connection.RemoteIpAddress), http.RequestAborted))
            {
                http.Response.StatusCode = RefusedKey(http, credentialId, client);
                return;
            }

            // A management key reads nothing, whatever its wraps open.
            SealedReader? reader = null;
            IReadOnlyList<string> readable = [];
            if (!management)
            {
                (reader, readable) = await keyring.ReadingAsync(result.Credential!, http.RequestAborted);
            }

            caller.Set(result.Credential!, secret, readable, reader);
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

    // A key that exists and is not valid: charged against that key at this client. An unreadable row is logged only within
    // that limit.
    private int RefusedKey(HttpContext http, Guid credentialId, IReadOnlyList<string> client, string? rowFault = null)
    {
        var withinLimit = limiters.CredentialFailures.TryAcquire(IdentityLimiters.CredentialAtClientKey(credentialId, client));
        if (withinLimit && rowFault is not null)
        {
            unreadable.Refused(credentialId, rowFault);
        }

        return Unauthorized(http, withinLimit);
    }

    // Null when the request may go on.
    private int? Refusal(HttpContext http, CredentialAuthResult result, Guid credentialId, IReadOnlyList<string> client)
    {
        switch (result.Outcome)
        {
            case CredentialAuthOutcome.Accepted:
                return limiters.CredentialRequests.TryAcquire(IdentityLimiters.CredentialKey(result.Credential!.Id))
                    ? null
                    : StatusCodes.Status429TooManyRequests;
            case CredentialAuthOutcome.Refused:
                return RefusedKey(http, credentialId, client, result.RowFault);
            default:
                return Unauthorized(http, limiters.UnknownCredentials.TryAcquire(client));
        }
    }
}
