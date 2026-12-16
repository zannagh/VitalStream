// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Ui;

/// <summary>
/// Unpairing through the Phones page of an account whose phone holds the keys, with the same passkey step-up as the JSON
/// route: another phone at once, the phone that holds the keys held for 24 hours; the page offers no pairing code.
/// </summary>
public sealed class DevicesPageTests
{
    private const string StepUpText = "from the last 10 minutes";

    [PostgresFact]
    public async Task Unpairing_NeedsAFreshPasskeySignIn()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, keyPhone) = await PhoneSetupFlows.PairedAsync(host);
        using var phone = await SyntheticPhone.SeededAsync(host, userId);
        using var apple = await IdentityFlows.SignedInAsync(host, userId, SignInMethod.Apple);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);

        var page = await browser.OpenAsync("/devices");
        var refused = await apple.SubmitAsync("/devices", "unpair", ("Device", phone.DeviceId.ToString()));
        Assert.Null(await UnpairedAtAsync(host, userId, phone.DeviceId));
        var unpaired = await browser.SubmitAsync("/devices", "unpair", ("Device", phone.DeviceId.ToString()));
        var held = await browser.SubmitAsync("/devices", "unpair", ("Device", keyPhone.DeviceId.ToString()));
        var after = await browser.OpenAsync("/devices");

        Assert.Contains("Unpair this phone", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("pairing code", page.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<svg class=\"qr\"", page.Html, StringComparison.Ordinal);
        MarkupAssert.NothingInline(page.Html);
        Assert.Contains(StepUpText, refused.Text, StringComparison.Ordinal);
        Assert.Equal("devices?done=unpaired", unpaired.Location?.TrimStart('/'));
        Assert.NotNull(await UnpairedAtAsync(host, userId, phone.DeviceId));
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/sync/v1/notices")).StatusCode);

        Assert.Equal("devices?done=held", held.Location?.TrimStart('/'));
        Assert.Null(await UnpairedAtAsync(host, userId, keyPhone.DeviceId));
        Assert.Contains("Unpairing held", after.Text, StringComparison.Ordinal);
        Assert.Contains("unless it refuses", after.Text, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await keyPhone.GetAsync("/sync/v1/notices")).StatusCode);
    }

    [PostgresFact]
    public async Task TheStepUp_EndsAfterTenMinutes()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);

        host.Clock.Advance(TimeSpan.FromMinutes(11));
        var late = await browser.SubmitAsync("/devices", "unpair", ("Device", phone.DeviceId.ToString()));
        using var json = await browser.DeleteAsync("/account/devices/" + phone.DeviceId);

        Assert.Contains(StepUpText, late.Text, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, json.StatusCode);
        Assert.Null(await UnpairedAtAsync(host, userId, phone.DeviceId));
    }

    [PostgresFact]
    public async Task AnotherOwnersPhone_AndAFormFromAnotherOrigin_UnpairNothing()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PhoneSetupFlows.PairedAsync(host);
        var (strangerId, _, _) = await PhoneSetupFlows.PairedAsync(host);
        using var stranger = await IdentityFlows.SignedInAsync(host, strangerId);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);

        var foreign = await stranger.SubmitAsync("/devices", "unpair", ("Device", phone.DeviceId.ToString()));
        browser.Origin = "https://attacker.test";
        var crossSite = await browser.SubmitAsync("/devices", "unpair", ("Device", phone.DeviceId.ToString()));

        Assert.Null(foreign.Location);
        Assert.Contains("That did not work", foreign.Text, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, crossSite.Status);
        Assert.Null(await UnpairedAtAsync(host, userId, phone.DeviceId));
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/notices")).StatusCode);
    }

    private static async Task<DateTimeOffset?> UnpairedAtAsync(IdentityHost host, Guid userId, Guid deviceId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Devices.Where(d => d.Id == deviceId).Select(d => d.RevokedAt).SingleAsync();
    }
}
