// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net.Http.Json;
using System.Text.Json;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>Accounts made with phone setup on, and their setup QR.</summary>
internal static class PhoneSetupFlows
{
    public static readonly (string, string) Enabled = ("VitalStream:PhoneSetup:Enabled", "true");

    /// <summary>The owner who claimed the instance, signed in with the passkey just made.</summary>
    public static async Task<(Guid UserId, Browser Browser)> OwnerAsync(IdentityHost host)
    {
        using var key = new SoftwareAuthenticator();
        var browser = host.NewBrowser();
        using var claimed = await PasskeyFlows.ClaimAsync(browser, key, await host.SetupTokenAsync());
        claimed.EnsureSuccessStatusCode();
        var account = await claimed.Content.ReadFromJsonAsync<JsonElement>();
        return (account.GetProperty("id").GetGuid(), browser);
    }

    /// <summary>The setup QR's fields, from a browser whose step-up holds.</summary>
    public static async Task<JsonElement> QrAsync(Browser browser)
    {
        var view = await browser.PostForJsonAsync("/account/setup/qr");
        return JsonDocument.Parse(view.GetProperty("qr").GetString()!).RootElement.Clone();
    }

    public static async Task<string> CodeAsync(Browser browser) => (await QrAsync(browser)).GetProperty("code").GetString()!;

    /// <summary>A phone enrolled with a fresh setup code from <paramref name="browser"/>.</summary>
    public static async Task<SyntheticPhone> EnrolledAsync(IdentityHost host, Browser browser)
    {
        var phone = SyntheticPhone.Unenrolled(host);
        using var enrolled = await phone.EnrolForSetupAsync(await CodeAsync(browser));
        enrolled.EnsureSuccessStatusCode();
        return phone;
    }
}
