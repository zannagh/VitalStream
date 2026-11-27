// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.Json;
using VitalStream.Authentication;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;

namespace VitalStream.Web.Identity;

/// <summary>Database, sessions and the <c>/auth</c> endpoints.</summary>
public static class IdentitySetup
{
    /// <summary>Requests per client address and minute to <c>/auth</c>, sign-in and sign-up included.</summary>
    public const int AuthRequestsPerMinute = 30;

    private const string AuthPolicy = "auth";

    public static void AddVitalStreamIdentity(this WebApplicationBuilder builder)
    {
        builder.Services.AddVitalStreamData(builder.Configuration);
        builder.Services.AddVitalStreamAuthentication();

        builder.Services.Configure<JsonOptions>(json => json.SerializerOptions.MaxDepth = 16);
        builder.Services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(AuthPolicy, PerClient(AuthRequestsPerMinute, TimeSpan.FromMinutes(1)));
        });

        // Nothing posts a form yet; when something does, its token cookie follows the same rules as the session cookie.
        builder.Services.AddAntiforgery(antiforgery =>
        {
            antiforgery.Cookie.Name = "__Host-vs_antiforgery";
            antiforgery.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            antiforgery.Cookie.SameSite = SameSiteMode.Strict;
        });
    }

    /// <summary>The session, then rate limits and antiforgery.</summary>
    public static void UseVitalStreamIdentity(this WebApplication app)
    {
        app.UseMiddleware<SessionMiddleware>();
        app.UseRateLimiter();
        app.UseAntiforgery();
    }

    public static void MapVitalStreamIdentityEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/auth").RequireRateLimiting(AuthPolicy);
        auth.MapAccount();
    }

    /// <summary>A fixed window per client address (after the trusted-proxy rules have set it).</summary>
    public static Func<HttpContext, RateLimitPartition<string>> PerClient(int permits, TimeSpan window)
    {
        return http => RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0 });
    }
}
