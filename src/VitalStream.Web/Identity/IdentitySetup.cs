// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using VitalStream.Authentication;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Web.Api;
using VitalStream.Web.Apple;
using VitalStream.Web.Credentials;
using VitalStream.Web.Devices;
using VitalStream.Web.Hosting;
using VitalStream.Web.Limits;
using VitalStream.Web.PhoneMoves;
using VitalStream.Web.PhoneRecovery;
using VitalStream.Web.PhoneSetup;
using VitalStream.Web.Reader;
using VitalStream.Web.Sealed;
using VitalStream.Web.Series;
using VitalStream.Web.Sync;
using VitalStream.Web.Webhooks;

namespace VitalStream.Web.Identity;

/// <summary>Database, sessions, passkeys and the <c>/auth</c> endpoints.</summary>
public static class IdentitySetup
{
    public static void AddVitalStreamIdentity(this WebApplicationBuilder builder)
    {
        builder.Services.AddVitalStreamData(builder.Configuration);
        builder.Services.AddVitalStreamAuthentication();
        builder.Services.AddSingleton<IdentityLimiters>();
        builder.Services.AddSingleton<VitalStream.Web.Sync.DeviceUploadGate>();
        builder.Services.AddOptions<PasskeyOptions>()
            .Configure<IOptions<HostingOptions>>((passkeys, hosting) =>
                passkeys.Origin = WebOrigin.TryNormalize(hosting.Value.PublicOrigin, out var origin) ? origin : null);

        builder.Services.Configure<JsonOptions>(json => json.SerializerOptions.MaxDepth = 16);
        builder.Services.AddSingleton<OpenSignUpLimiter>();
        builder.Services.AddSingleton<SeriesGate>();
        builder.Services.AddScoped<SetupStartChecks>();
        builder.Services.AddScoped<DeviceCaller>();
        builder.Services.AddScoped<ApiCaller>();
        builder.Services.AddScoped<BrowserCaller>();
        builder.Services.AddSingleton<ReaderAssets>();

        // Every page form carries a token, and linking Apple sends one in the header (GET /auth/antiforgery hands it
        // out). Apple's sign-in state has a key ring of its own and leaves the default data protection alone. The cookie follows the same rules as the session cookie. Development serves
        // plain HTTP, where a cookie that must be Secure (and so the __Host- name) cannot work.
        var development = builder.Environment.IsDevelopment();
        builder.Services.AddAntiforgery(antiforgery =>
        {
            antiforgery.HeaderName = "X-CSRF-TOKEN";
            antiforgery.Cookie.Name = development ? "vs_antiforgery" : "__Host-vs_antiforgery";
            antiforgery.Cookie.SecurePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            antiforgery.Cookie.SameSite = SameSiteMode.Strict;
        });
    }

    /// <summary>
    /// Static files first (they need no session), then the limit on session lookups, the session and antiforgery. The
    /// sync API and the REST API skip the session: they accept bearer credentials only (device and API credentials),
    /// each checked by its own middleware, and a cookie there must not count.
    /// </summary>
    public static void UseVitalStreamIdentity(this WebApplication app)
    {
        // The browser reader's files are named by their content (ReaderAssets), so a browser may keep them for good.
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = file =>
            {
                if (ReaderAssets.IsImmutable(file.Context.Request.Path))
                {
                    file.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
                }
            },
        });
        app.UseWhen(
            http => !SyncPaths.IsSync(http.Request.Path) && !ApiPaths.IsApi(http.Request.Path),
            branch => branch.UseMiddleware<SessionLookupLimitMiddleware>().UseMiddleware<SessionMiddleware>());
        app.UseWhen(http => SyncPaths.IsSync(http.Request.Path), branch => branch.UseMiddleware<DeviceAuthMiddleware>());
        app.UseWhen(http => ApiPaths.IsApi(http.Request.Path), branch => branch.UseMiddleware<ApiAuthMiddleware>());
        app.UseAntiforgery();
    }

    public static void MapVitalStreamIdentityEndpoints(this WebApplication app)
    {
        var limiters = app.Services.GetRequiredService<IdentityLimiters>();
        var auth = app.MapGroup("/auth").AddEndpointFilter(new ClientBudgetFilter(limiters.Auth, exemptSignedInReads: true));
        auth.MapInstance();
        auth.MapRegistration();
        auth.MapLogin();
        auth.MapSignUp();
        auth.MapAccount();
        auth.MapApple(app.Services);

        var account = app.MapGroup("/account").AddEndpointFilter(new ClientBudgetFilter(limiters.Auth, exemptSignedInReads: true));
        account.MapAccountSetup();
        account.MapUnlock();
        account.MapKeyLifecycle();
        account.MapContextData();
        account.MapKeyRotation();
        account.MapReset();
        account.MapDeletion();
        account.MapExport();
        account.MapNotices();
        account.MapPasskeys();
        account.MapDevices();
        account.MapBrowserReaders();
        account.MapSealedReads();
        account.MapDeviceData();
        account.MapHistoryRetirements();
        account.MapCredentials();
        account.MapWebhooks();
        account.MapWebhookDeliveries();
        account.MapManagementKeys();
        account.MapPhoneMove();
        account.MapPhoneRecovery();
        account.MapPhoneSetup();
        app.MapSeries(limiters);
    }
}
