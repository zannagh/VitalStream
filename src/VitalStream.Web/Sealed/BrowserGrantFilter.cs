// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Globalization;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Http.Features;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Sessions;
using VitalStream.Crypto.ReaderGrants;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Sealed;

/// <summary>
/// Lets a sealed read through only for a browser reader that proves itself on every request (docs/web-reading.md), in this
/// order: a session (401); fewer than <see cref="IdentityLimiters.BrowserGrantFailuresPerWindow"/> refused checks for it
/// (429); an account whose phone holds its keys (404, before anything else is told); a session at most
/// <see cref="BrowserReaderPolicy.MaxSignInAge"/> old (403); the grant id, time and MAC headers (400); a time within
/// <see cref="MaxSkew"/> of the server's (else 401 with the server's time in <see cref="ServerTimeHeader"/> and the body,
/// so a browser with a wrong clock can sign again; it says nothing about the grant and is not counted); a MAC under the
/// grant's signing key over the method, the request target as sent, the grant id and that time (404, as for an unknown
/// grant); a grant in force (403); 503 when the anchor does not vouch for the manifest. Every other refusal after the
/// account check counts against the session's budget.
/// </summary>
public sealed class BrowserGrantFilter : IEndpointFilter
{
    public const string GrantHeader = "X-VS-Grant";

    public const string TimeHeader = "X-VS-Time";

    public const string AuthHeader = "X-VS-Auth";

    public const string ServerTimeHeader = "X-VS-Server-Time";

    /// <summary>
    /// Set to <see cref="Forget"/> on the refusals that mean this browser's grant is gone or not its own (an account whose
    /// phone does not hold the keys, an unknown grant, a wrong MAC, a grant not in force), so the browser forgets its key
    /// on those only, never on a 403 a read gives for a group the grant does not open.
    /// </summary>
    public const string ReaderHeader = "X-VS-Reader";

    public const string Forget = "forget";

    public static readonly TimeSpan MaxSkew = TimeSpan.FromMinutes(2);

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        http.Response.Headers.CacheControl = "no-store";
        var services = http.RequestServices;
        var (access, user, limiters) = (services.GetRequiredService<BrowserReaderAccess>(), services.GetRequiredService<RequestUser>(), services.GetRequiredService<IdentityLimiters>());
        if (user is not { UserId: { } userId, SessionId: { } sessionId })
        {
            return Results.Unauthorized();
        }

        var budget = IdentityLimiters.SessionKey(sessionId);
        if (!limiters.BrowserGrantFailures.HasPermit(budget))
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        if (!await access.IsPhoneAccountAsync(userId, http.RequestAborted))
        {
            http.Response.Headers[ReaderHeader] = Forget;
            return Results.NotFound();
        }

        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        if (!BrowserReaderPolicy.IsRecentSignIn(user.SignedInAt, now))
        {
            return Refuse(limiters, budget, StatusCodes.Status403Forbidden);
        }

        if (!TryReadHeaders(http.Request, out var grantId, out var timeMs, out var mac))
        {
            return Refuse(limiters, budget, StatusCodes.Status400BadRequest);
        }

        var nowMs = now.ToUnixTimeMilliseconds();
        if (Int128.Abs((Int128)nowMs - timeMs) > (long)MaxSkew.TotalMilliseconds)
        {
            http.Response.Headers[ServerTimeHeader] = nowMs.ToString(CultureInfo.InvariantCulture);
            return Results.Json(new ServerTimeView(nowMs), statusCode: StatusCodes.Status401Unauthorized);
        }

        var message = ReaderAuthKey.Message(http.Request.Method, Target(http), grantId, timeMs);
        var granted = await access.AuthorizeAsync(userId, grantId, message, mac, http.RequestAborted);
        switch (granted.Outcome)
        {
            case BrowserAccessOutcome.Granted:
                services.GetRequiredService<BrowserCaller>().Set(granted);
                return await next(context);
            case BrowserAccessOutcome.Unavailable:
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            case BrowserAccessOutcome.NotInForce:
                http.Response.Headers[ReaderHeader] = Forget;
                return Refuse(limiters, budget, StatusCodes.Status403Forbidden);
            default:
                http.Response.Headers[ReaderHeader] = Forget;
                return Refuse(limiters, budget, StatusCodes.Status404NotFound);
        }
    }

    // The request target exactly as the browser sent and signed it: path and query, still escaped.
    private static string Target(HttpContext http) =>
        http.Features.Get<IHttpRequestFeature>()?.RawTarget is { Length: > 0 } raw ? raw : http.Request.GetEncodedPathAndQuery();

    private static bool TryReadHeaders(HttpRequest request, out Guid grantId, out long timeMs, out byte[] mac)
    {
        (grantId, timeMs, mac) = (Guid.Empty, 0, []);
        var headers = request.Headers;
        if (headers[GrantHeader] is not [{ } grant] || !Guid.TryParseExact(grant, "D", out grantId)
            || headers[TimeHeader] is not [{ } at] || !long.TryParse(at, NumberStyles.None, CultureInfo.InvariantCulture, out timeMs)
            || headers[AuthHeader] is not [{ } auth] || auth.Length != Base64Url.GetEncodedLength(ReaderAuthKey.MacSize))
        {
            return false;
        }

        mac = new byte[ReaderAuthKey.MacSize];
        return Base64Url.TryDecodeFromChars(auth, mac, out var written) && written == ReaderAuthKey.MacSize;
    }

    private static IResult Refuse(IdentityLimiters limiters, IReadOnlyList<string> budget, int status)
    {
        limiters.BrowserGrantFailures.TryAcquire(budget);
        return Results.StatusCode(status);
    }
}
