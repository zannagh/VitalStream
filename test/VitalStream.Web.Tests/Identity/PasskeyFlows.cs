// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Passkeys;
using VitalStream.Core.Entities;

namespace VitalStream.Web.Tests.Identity;

/// <summary>The steps a browser takes to claim, register and sign in, so tests can stop or repeat any of them.</summary>
internal static class PasskeyFlows
{
    public static Task<JsonElement> StartClaimAsync(Browser browser, string setupToken, string name = "Synthetic Owner")
    {
        return browser.PostForJsonAsync("/auth/claim", new { setupToken, name });
    }

    public static Task<HttpResponseMessage> FinishRegistrationAsync(
        Browser browser,
        SoftwareAuthenticator authenticator,
        JsonElement started)
    {
        var credential = authenticator.Create(started.GetProperty("options"));
        return browser.PostAsync("/auth/register", Finish(started, credential));
    }

    public static async Task<HttpResponseMessage> ClaimAsync(
        Browser browser,
        SoftwareAuthenticator authenticator,
        string setupToken,
        string name = "Synthetic Owner")
    {
        var started = await StartClaimAsync(browser, setupToken, name);
        return await FinishRegistrationAsync(browser, authenticator, started);
    }

    public static Task<JsonElement> StartLoginAsync(Browser browser) => browser.PostForJsonAsync("/auth/login/start");

    public static Task<HttpResponseMessage> FinishLoginAsync(
        Browser browser,
        SoftwareAuthenticator authenticator,
        JsonElement started)
    {
        var credential = authenticator.Get(started.GetProperty("options"));
        return browser.PostAsync("/auth/login", Finish(started, credential));
    }

    public static async Task<HttpResponseMessage> LoginAsync(Browser browser, SoftwareAuthenticator authenticator)
    {
        return await FinishLoginAsync(browser, authenticator, await StartLoginAsync(browser));
    }

    /// <summary>
    /// An account whose passkey is <paramref name="authenticator"/>, written straight to the database and tagged with the
    /// host's key as the server tags it (<paramref name="tagged"/> false: a row planted without the key).
    /// </summary>
    public static async Task<Guid> SeedAccountAsync(IdentityHost host, SoftwareAuthenticator authenticator, bool tagged = true)
    {
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        await AddPasskeyAsync(host, userId, authenticator, tagged);
        return userId;
    }

    /// <summary>Adds <paramref name="authenticator"/> as a passkey of <paramref name="userId"/>, straight to the database.</summary>
    public static async Task AddPasskeyAsync(IdentityHost host, Guid userId, SoftwareAuthenticator authenticator, bool tagged)
    {
        authenticator.UserHandle = userId.ToByteArray();
        var passkey = new Passkey
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            CredentialId = authenticator.CredentialId,
            PublicKey = authenticator.CosePublicKey(),
            CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
        };
        passkey.RowMac = tagged ? host.Factory.Services.GetRequiredService<PasskeyIntegrity>().Tag(passkey) : null;
        await using var context = host.Contexts.For(userId);
        context.Passkeys.Add(passkey);
        await context.SaveChangesAsync();
    }

    public static object Finish(JsonElement started, JsonObject credential)
    {
        return new JsonObject
        {
            ["ceremony"] = started.GetProperty("ceremony").GetString(),
            ["credential"] = credential,
        };
    }
}
