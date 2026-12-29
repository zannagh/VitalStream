// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Identity;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Ui;
using static VitalStream.Web.Tests.Devices.PhoneManifestChainTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>The consent text on the pages, and what a new version of it asks of accounts that agreed to an older one.</summary>
[Trait("Db", "Postgres")]
public sealed class ConsentVersionTests
{
    private const string PreviousVersion = "2026-12-11";

    [PostgresFact]
    public async Task SetupPage_ShowsTheOperatorsDetailsAndPolicyLink_FromConfiguration()
    {
        await using var host = IdentityHost.Start(
            ("VitalStream:Consent:OperatorName", "Example Health"),
            ("VitalStream:Consent:OperatorContact", "privacy@example.org"),
            ("VitalStream:Consent:PrivacyPolicyUrl", "https://example.org/privacy"));
        var (_, browser) = await PhoneSetupFlows.OwnerAsync(host, consent: false);

        var page = await browser.OpenAsync("/setup");

        Assert.Contains("Who is responsible: Example Health, the operator of this server.", page.Text, StringComparison.Ordinal);
        Assert.Contains("go to Example Health at privacy@example.org.", page.Text, StringComparison.Ordinal);
        Assert.Contains("<a href=\"https://example.org/privacy\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("not a medical device", page.Text, StringComparison.Ordinal);
        MarkupAssert.NothingInline(page.Html);
    }

    [PostgresFact]
    public async Task SetupPage_WithoutOperatorSettings_SpeaksOfTheOperatorOfThisServer()
    {
        await using var host = IdentityHost.Start();
        var (_, browser) = await PhoneSetupFlows.OwnerAsync(host, consent: false);

        var page = await browser.OpenAsync("/setup");

        Assert.Contains("Who is responsible: the operator of this server.", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("privacy policy:", page.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task ReadyAccount_WithAnOlderConsent_CanSignInAndSync_SeesANote_AndAgreesOnTheConsentPage()
    {
        await using var host = IdentityHost.Start();
        var (userId, setupBrowser, phone) = await ReadyAsync(host);
        using var setupSession = setupBrowser;
        using var syncing = phone;
        using var authenticator = new SoftwareAuthenticator();
        await PasskeyFlows.AddPasskeyAsync(host, userId, authenticator, tagged: true);
        await SetConsentVersionAsync(host, userId, PreviousVersion);

        using var browser = host.NewBrowser();
        using var signIn = await PasskeyFlows.LoginAsync(browser, authenticator);
        using var synced = await phone.GetAsync("/sync/v1/writes");
        var overview = await browser.OpenAsync("/");
        using var setup = await browser.GetAsync("/account/setup");
        var state = await setup.Content.ReadFromJsonAsync<JsonElement>();
        var asking = await browser.OpenAsync("/consent");
        var agreed = await browser.SubmitAsync("/consent", "consent-again", ("Consent", "true"), ("ConsentVersion", PageForms.Hidden(asking.Html, "ConsentVersion")));
        var after = await browser.OpenAsync("/");

        Assert.Equal(HttpStatusCode.NoContent, signIn.StatusCode);
        Assert.Equal(HttpStatusCode.OK, synced.StatusCode);
        Assert.Equal(HttpStatusCode.OK, overview.Status);
        Assert.Contains("The privacy text changed", overview.Text, StringComparison.Ordinal);
        Assert.Contains("href=\"/consent\"", overview.Html, StringComparison.Ordinal);
        Assert.False(state.GetProperty("consented").GetBoolean());
        Assert.Contains("consent-again", asking.Html, StringComparison.Ordinal);
        Assert.Contains("You agreed to this text on", agreed.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("The privacy text changed", after.Text, StringComparison.Ordinal);
        Assert.Equal(ConsentText.Version, await ConsentVersionAsync(host, userId));
    }

    [PostgresFact]
    public async Task ReadyAccount_OnTheCurrentConsent_IsNotAskedAgain_AndCannotRestampIt()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, phone) = await ReadyAsync(host);
        using var syncing = phone;

        var overview = await browser.OpenAsync("/");
        var page = await browser.OpenAsync("/consent");
        using var again = await browser.PostAsync("/account/setup/consent", new { consent = true, consentVersion = ConsentText.Version });

        Assert.DoesNotContain("The privacy text changed", overview.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("consent-again", page.Html, StringComparison.Ordinal);
        Assert.Contains("You agreed to this text on", page.Text, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [PostgresFact]
    public async Task OlderConsentVersion_IsRefused_WhenAgreeing()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await ReadyAsync(host);
        using var syncing = phone;
        await SetConsentVersionAsync(host, userId, PreviousVersion);

        using var refused = await browser.PostAsync("/account/setup/consent", new { consent = true, consentVersion = PreviousVersion });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(PreviousVersion, await ConsentVersionAsync(host, userId));
    }

    // An owner whose phone finished setup, with the browser still signed in.
    private static async Task<(Guid UserId, Browser Browser, SyntheticPhone Phone)> ReadyAsync(IdentityHost host)
    {
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);
        using var chain = new SyntheticPhoneChain(userId, phone.DeviceId);
        (await PhoneSetupFlows.CompleteAsync(phone, PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host))))).EnsureSuccessStatusCode();
        return (userId, browser, phone);
    }

    private static async Task SetConsentVersionAsync(IdentityHost host, Guid userId, string version)
    {
        await using var context = host.Contexts.For(userId);
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.ConsentVersion, version));
    }

    private static async Task<string?> ConsentVersionAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Users.Select(u => u.ConsentVersion).SingleAsync();
    }
}
