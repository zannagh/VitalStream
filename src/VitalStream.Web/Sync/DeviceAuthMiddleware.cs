// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using VitalStream.Authentication.Devices;
using VitalStream.Web.Hosting;
using VitalStream.Web.Limits;
using VitalStream.Web.Security;

namespace VitalStream.Web.Sync;

/// <summary>
/// Authenticates every <c>/sync</c> request except enrollment, before its body is read or bound: a declared body above
/// the endpoint's limit gets 413, a missing or wrong credential 401, and only then does the endpoint run. The credential
/// is always checked first (one lookup by device id and a SHA-256), so a correct one is never refused for someone
/// else's failures. Failures are charged afterwards: for an existing device per client address and device, otherwise
/// per client address; past the limit the answer is 429. Conflicting proposals count against the device's own budget.
/// </summary>
public sealed class DeviceAuthMiddleware(RequestDelegate next, IdentityLimiters limiters)
{
    public async Task InvokeAsync(HttpContext http, DeviceAuthenticator authenticator, DeviceCaller caller)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!RequestBodyLimit.TryApply(http, SyncPaths.BodyLimit(http.Request)))
        {
            http.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }

        if (SyncPaths.IsEnrollment(http.Request))
        {
            await next(http);
            return;
        }

        if (!TryReadNextHash(http.Request, out var nextHash))
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var result = await authenticator.AuthenticateAsync(BearerToken.Read(http.Request), nextHash, http.RequestAborted);
        if (Refusal(http, result) is { } status)
        {
            http.Response.StatusCode = status;
            return;
        }

        // A phone whose unpairing is held back for a pending reset or deletion may only cancel it.
        if (result.CancelOnly && !(HttpMethods.IsDelete(http.Request.Method) && SyncPaths.IsCancel(http.Request.Path)))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        // A recovery device may only read the manifest chain, the recovery seal and notices.
        if (result.Recovery && !SyncPaths.IsRecoveryAllowed(http.Request))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        // The phone that enrolled with a setup code may only finish the setup, read the phone manifest and notices.
        if (result.SetupPhone && !SyncPaths.IsSetupPhoneAllowed(http.Request))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        caller.Set(result);
        await next(http);
    }

    // Null when the request may go on.
    private int? Refusal(HttpContext http, DeviceAuthResult result)
    {
        var client = ClientKey.For(http.Connection.RemoteIpAddress);
        switch (result.Outcome)
        {
            case DeviceAuthOutcome.Accepted:
                return limiters.DeviceRequests.TryAcquire(IdentityLimiters.DeviceKey(result.DeviceId)) ? null : StatusCodes.Status429TooManyRequests;
            case DeviceAuthOutcome.Conflict:
                limiters.DeviceRequests.TryAcquire(IdentityLimiters.DeviceKey(result.DeviceId));
                return StatusCodes.Status409Conflict;
            case DeviceAuthOutcome.Unavailable:
                // As for any head the anchor does not vouch for; charged like a failure, as the credential was not checked.
                return limiters.DeviceFailures.TryAcquire(IdentityLimiters.DeviceAtClientKey(result.DeviceId, client))
                    ? StatusCodes.Status503ServiceUnavailable
                    : StatusCodes.Status429TooManyRequests;
            case DeviceAuthOutcome.Refused:
                return Unauthorized(http, limiters.DeviceFailures.TryAcquire(IdentityLimiters.DeviceAtClientKey(result.DeviceId, client)));
            default:
                return Unauthorized(http, limiters.UnknownCredentials.TryAcquire(client));
        }
    }

    private static int Unauthorized(HttpContext http, bool withinLimit)
    {
        http.Response.Headers.WWWAuthenticate = "Bearer";
        return withinLimit ? StatusCodes.Status401Unauthorized : StatusCodes.Status429TooManyRequests;
    }

    private static bool TryReadNextHash(HttpRequest request, out byte[]? hash)
    {
        hash = null;
        var values = request.Headers[SyncPaths.NextSecretHeader];
        if (values.Count == 0)
        {
            return true;
        }

        var text = values.Count == 1 ? values[0] : null;
        if (text is null || text.Length != Base64Url.GetEncodedLength(DeviceCredential.HashSize) || !Base64Url.IsValid(text))
        {
            return false;
        }

        hash = Base64Url.DecodeFromChars(text);
        return hash.Length == DeviceCredential.HashSize;
    }
}
