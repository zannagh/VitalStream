// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Apple;
using VitalStream.Core.Entities;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Apple;

/// <summary>The web host with Sign in with Apple enabled against a <see cref="FakeApple"/>, and the steps of a round trip.</summary>
internal sealed class AppleHost : IAsyncDisposable
{
    public const string AppleOrigin = "https://appleid.apple.com";

    private readonly string keyRing = Path.Combine(Path.GetTempPath(), "vitalstream-apple-" + Guid.NewGuid().ToString("N"));

    private AppleHost(params (string Key, string Value)[] extra)
    {
        Host = IdentityHost.Start(
            services => services.AddHttpClient(AppleUrls.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Apple.Handler()),
            [.. Apple.Settings(keyRing), .. extra]);
    }

    public FakeApple Apple { get; } = new();

    public IdentityHost Host { get; }

    public static AppleHost Start(params (string Key, string Value)[] extra) => new(extra);

    public static string NewSubject() => "000000." + Guid.NewGuid().ToString("N") + ".0000";

    /// <summary>Starts a sign-in (or, with a path, a link) and returns the state and nonce from the authorization URL.</summary>
    public static async Task<(string State, string Nonce)> StartAsync(Browser browser, string path = "/auth/apple/start")
    {
        var started = await browser.PostForJsonAsync(path);
        var query = QueryHelpers.ParseQuery(new Uri(started.GetProperty("url").GetString()!).Query);
        return (query["state"].ToString(), query["nonce"].ToString());
    }

    /// <summary>Apple's form post back, as the browser sends it: cross-site, so without the Lax session cookie.</summary>
    public static async Task<HttpResponseMessage> CallbackAsync(Browser browser, string state, string? code = null, string? error = null)
    {
        var form = new Dictionary<string, string> { ["state"] = state };
        if (code is not null)
        {
            form["code"] = code;
        }

        if (error is not null)
        {
            form["error"] = error;
        }

        var session = browser.Session;
        var origin = browser.Origin;
        browser.Session = null;
        browser.Origin = AppleOrigin;
        try
        {
            return await browser.PostFormAsync(AppleUrls.CallbackPath, form);
        }
        finally
        {
            browser.Origin = origin;
            browser.Session ??= session;
        }
    }

    /// <summary>The outcome named in a callback's redirect.</summary>
    public static string Outcome(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.StartsWith("/?apple=", location, StringComparison.Ordinal);
        return location["/?apple=".Length..];
    }

    public static async Task UseAntiforgeryAsync(Browser browser)
    {
        using var response = await browser.GetAsync("/auth/antiforgery");
        response.EnsureSuccessStatusCode();
        var view = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
        browser.Headers[view.GetProperty("headerName").GetString()!] = view.GetProperty("token").GetString()!;
    }

    /// <summary>A code the fake token endpoint redeems for an identity token for the web.</summary>
    public string Code(string subject, string nonce, Action<Dictionary<string, object>>? change = null) =>
        Apple.IssueCode(Apple.IdToken(subject, FakeApple.ServicesId, nonce, Host.Clock.Now, change));

    /// <summary>Links straight in the database, tagged as the server tags (<paramref name="tagged"/> false: a planted link).</summary>
    public async Task LinkDirectlyAsync(Guid userId, string subject, string? email = null, bool tagged = true)
    {
        var link = new AppleAccount
        {
            Id = Guid.NewGuid(), UserId = userId, Subject = subject, Email = email,
            LinkedAt = DateTimeOffset.FromUnixTimeMilliseconds(Host.Clock.Now.ToUnixTimeMilliseconds()),
        };
        link.RowMac = tagged ? Host.Factory.Services.GetRequiredService<AppleAccountIntegrity>().Tag(link) : null;
        await using var context = Host.Contexts.For(userId);
        context.AppleAccounts.Add(link);
        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Links a new Apple account to <paramref name="userId"/> and keeps its refresh token, as a link made on the web does;
    /// returns the code the token came with. For accounts that cannot start a link on the web (the phone holds their keys).
    /// </summary>
    public async Task<string> LinkedWithTokenAsync(Guid userId)
    {
        var subject = NewSubject();
        var code = Code(subject, "seeded");
        await LinkDirectlyAsync(userId, subject);
        await using var context = Host.Contexts.For(userId);
        var link = await context.AppleAccounts.AsNoTracking().SingleAsync();
        Host.Factory.Services.GetRequiredService<AppleRefreshTokens>().Keep(link, FakeApple.RefreshTokenFor(code));
        return code;
    }

    public async ValueTask DisposeAsync()
    {
        await Host.DisposeAsync();
        Apple.Dispose();
        if (Directory.Exists(keyRing))
        {
            Directory.Delete(keyRing, recursive: true);
        }
    }
}
