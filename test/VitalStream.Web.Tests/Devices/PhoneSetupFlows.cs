// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using VitalStream.Web.Identity;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>Accounts made with phone setup on, and their setup QR.</summary>
internal static class PhoneSetupFlows
{
    public static readonly (string, string) Enabled = ("VitalStream:PhoneSetup:Enabled", "true");

    /// <summary>The owner who claimed the instance, signed in with the passkey just made, and (unless told otherwise) consented.</summary>
    public static async Task<(Guid UserId, Browser Browser)> OwnerAsync(IdentityHost host, bool consent = true)
    {
        using var key = new SoftwareAuthenticator();
        var browser = host.NewBrowser();
        using var claimed = await PasskeyFlows.ClaimAsync(browser, key, await host.SetupTokenAsync());
        claimed.EnsureSuccessStatusCode();
        var account = await claimed.Content.ReadFromJsonAsync<JsonElement>();
        if (consent)
        {
            await ConsentAsync(browser);
        }

        return (account.GetProperty("id").GetGuid(), browser);
    }

    /// <summary>The owner agrees to the current health-data consent, as the setup page asks first.</summary>
    public static async Task ConsentAsync(Browser browser)
    {
        using var consented = await browser.PostAsync("/account/setup/consent", new { consent = true, consentVersion = ConsentText.Version });
        consented.EnsureSuccessStatusCode();
    }

    /// <summary>What the phone sends to finish setup: <paramref name="genesis"/>, a seal per key it lists, and the recovery seal.</summary>
    public static object CompleteBody(SyntheticPhoneChain chain, byte[] genesis, bool skipAGroup = false) => new
    {
        manifest = genesis,
        seals = chain.Groups.Skip(skipAGroup ? 1 : 0)
            .Select(g => new { target = g.Group, groupEpoch = g.GroupEpoch, publicKey = g.PublicKey, @sealed = RandomNumberGenerator.GetBytes(80) })
            .Append(new { target = "identity", groupEpoch = 0L, publicKey = chain.IdentityPublicKey, @sealed = RandomNumberGenerator.GetBytes(80) }),
        recovery = new { recoveryId = Guid.NewGuid(), @sealed = RandomNumberGenerator.GetBytes(80), verifier = RandomNumberGenerator.GetBytes(32) },
    };

    /// <summary>The setup phone sends its genesis with seals; the chain must name the phone's device as its phone.</summary>
    public static Task<HttpResponseMessage> CompleteAsync(SyntheticPhone phone, object body) =>
        phone.SendAsync(HttpMethod.Post, "/sync/v1/setup/complete", body: body);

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
