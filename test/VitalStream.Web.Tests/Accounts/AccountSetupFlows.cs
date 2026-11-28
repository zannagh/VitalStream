// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net.Http.Json;
using System.Text.Json;
using VitalStream.Web.Identity;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>Drives account setup the way the setup page does.</summary>
internal static class AccountSetupFlows
{
    public static async Task<JsonElement> ViewAsync(Browser browser) =>
        await (await browser.GetAsync("/account/setup")).Content.ReadFromJsonAsync<JsonElement>();

    public static object Body(string passphrase, string? offerToken = null, bool consent = true, string version = ConsentText.Version) =>
        new { name = "Synthetic Member", consent, consentVersion = version, passphrase, offerToken };

    /// <summary>Starts setup with the offered phrase; returns it, its token and the recovery code.</summary>
    public static async Task<(string Passphrase, string Token, string RecoveryCode)> StartWithOfferAsync(Browser browser)
    {
        var view = await ViewAsync(browser);
        var passphrase = view.GetProperty("offeredPassphrase").GetString()!;
        var token = view.GetProperty("offerToken").GetString()!;
        var started = await browser.PostForJsonAsync("/account/setup", Body(passphrase, token));
        return (passphrase, token, started.GetProperty("recoveryCode").GetString()!);
    }

    public static Task<HttpResponseMessage> ConfirmAsync(Browser browser, string lastGroup) =>
        browser.PostAsync("/account/setup/confirm", new { lastGroup });

    public static string LastGroup(string recoveryCode) => recoveryCode[(recoveryCode.LastIndexOf('-') + 1)..];

    /// <summary>A full setup; returns the passphrase and the recovery code.</summary>
    public static async Task<(string Passphrase, string RecoveryCode)> SetUpAsync(Browser browser)
    {
        var (passphrase, _, code) = await StartWithOfferAsync(browser);
        (await ConfirmAsync(browser, LastGroup(code).ToLowerInvariant())).EnsureSuccessStatusCode();
        return (passphrase, code);
    }
}
