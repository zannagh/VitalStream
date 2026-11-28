// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http.Json;
using VitalStream.Authentication;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Identity;

/// <summary>Database, sessions and the <c>/auth</c> endpoints.</summary>
public static class IdentitySetup
{
    public static void AddVitalStreamIdentity(this WebApplicationBuilder builder)
    {
        builder.Services.AddVitalStreamData(builder.Configuration);
        builder.Services.AddVitalStreamAuthentication();
        builder.Services.AddSingleton<IdentityLimiters>();

        builder.Services.Configure<JsonOptions>(json => json.SerializerOptions.MaxDepth = 16);

        // Nothing posts a form yet; when something does, its token cookie follows the same rules as the session cookie.
        builder.Services.AddAntiforgery(antiforgery =>
        {
            antiforgery.Cookie.Name = "__Host-vs_antiforgery";
            antiforgery.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            antiforgery.Cookie.SameSite = SameSiteMode.Strict;
        });
    }

    /// <summary>The limit on session lookups, the session, then antiforgery.</summary>
    public static void UseVitalStreamIdentity(this WebApplication app)
    {
        app.UseMiddleware<SessionLookupLimitMiddleware>();
        app.UseMiddleware<SessionMiddleware>();
        app.UseAntiforgery();
    }

    public static void MapVitalStreamIdentityEndpoints(this WebApplication app)
    {
        var limiters = app.Services.GetRequiredService<IdentityLimiters>();
        var auth = app.MapGroup("/auth").AddEndpointFilter(new ClientBudgetFilter(limiters.Auth, exemptSignedInReads: true));
        auth.MapAccount();
    }
}
