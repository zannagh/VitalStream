// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Ui;
using static VitalStream.Web.Tests.Devices.PhoneManifestChainTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>An account whose setup has not finished: held to the setup, on the pages and the account endpoints.</summary>
[Trait("Db", "Postgres")]
public sealed class PendingSetupGuardTests
{
    private static readonly (string Method, string Path)[] Held =
    [
        ("GET", "/account/devices"),
        ("POST", "/account/devices/pairing"),
        ("POST", "/account/credentials"),
        ("POST", "/account/webhooks"),
        ("POST", "/account/management-keys"),
        ("GET", "/account/browser-readers"),
        ("POST", "/account/export"),
        ("POST", "/account/reset"),
        ("POST", "/auth/invites"),
        ("POST", "/account/setup"),
        ("POST", "/account/setup/confirm"),
    ];

    [PostgresFact]
    public async Task PendingAccount_GetsSetupRefusals_AndPagesSendItToSetup_UntilItIsReady()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);

        foreach (var (method, path) in Held)
        {
            using var refused = await SendAsync(browser, method, path);
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains("\"reason\":\"setup\"", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Equal("/setup", (await browser.OpenAsync("/")).Location);
        Assert.Equal("/setup", (await browser.OpenAsync("/devices")).Location);
        Assert.Equal("/setup", (await browser.OpenAsync("/setup/confirm")).Location);
        Assert.Equal(HttpStatusCode.OK, (await browser.OpenAsync("/setup")).Status);
        Assert.Equal(HttpStatusCode.OK, (await browser.OpenAsync("/security/passkeys")).Status);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/account/passkeys")).StatusCode);

        using var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);
        using var chain = new SyntheticPhoneChain(userId, phone.DeviceId);
        (await PhoneSetupFlows.CompleteAsync(phone, PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host))))).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/account/devices")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsync("/auth/invites")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.OpenAsync("/")).Status);
    }

    [PostgresFact]
    public async Task SetupPage_AsksForConsent_ThenShowsTheAppAndAFreshQr_AndOffersASecondPasskey()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled, ("VitalStream:PhoneSetup:AppLink", "https://testflight.apple.com/join/example"));
        using var key = new SoftwareAuthenticator();
        using var browser = host.NewBrowser();
        (await PasskeyFlows.ClaimAsync(browser, key, await host.SetupTokenAsync())).EnsureSuccessStatusCode();

        var asking = await browser.OpenAsync("/setup");
        var consented = await browser.SubmitAsync("/setup", "setup-consent", ("Consent", "true"), ("ConsentVersion", PageForms.Hidden(asking.Html, "ConsentVersion")));
        var again = await browser.OpenAsync("/setup");

        Assert.Contains("Consent to processing health data", asking.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("passphrase", asking.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<svg class=\"qr\"", asking.Html, StringComparison.Ordinal);
        Assert.Contains("<svg class=\"qr\"", consented.Html, StringComparison.Ordinal);
        Assert.Contains("https://testflight.apple.com/join/example", consented.Html, StringComparison.Ordinal);
        Assert.Contains("/security/passkeys", consented.Html, StringComparison.Ordinal);
        Assert.Contains("/js/setup.js", consented.Html, StringComparison.Ordinal);
        MarkupAssert.NothingInline(consented.Html);
        Assert.NotEqual(PathOf(consented.Html), PathOf(again.Html));
    }

    private static Task<HttpResponseMessage> SendAsync(Browser browser, string method, string path) =>
        method == "GET" ? browser.GetAsync(path) : browser.PostAsync(path, new { });

    // The QR's drawing: a new code on every view draws another one.
    private static string PathOf(string html)
    {
        var start = html.IndexOf("<path d=\"", StringComparison.Ordinal);
        return html[start..html.IndexOf("\"", start + 9, StringComparison.Ordinal)];
    }
}
