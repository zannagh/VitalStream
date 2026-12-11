// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Ui;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Pairing and unpairing through the page, with the same step-up as the JSON routes.</summary>
public sealed class DevicesPageTests
{
    private const string QrMarker = "<svg class=\"qr\"";

    [PostgresFact]
    public async Task PairingAndUnpairing_NeedARecentPassphrase()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (passphrase, _) = await AccountSetupFlows.SetUpAsync(host, userId);
        var deviceId = await SeedDeviceAsync(host, userId);

        var pairRefused = await browser.SubmitAsync("/devices", "pair");
        var unpairRefused = await browser.SubmitAsync("/devices", "unpair", ("Device", deviceId.ToString()));
        Assert.Null(await UnpairedAtAsync(host, userId, deviceId));
        var back = await browser.UnlockThroughPageAsync(passphrase, "/unlock?next=devices");
        var paired = await browser.SubmitAsync("/devices", "pair");
        var unpaired = await browser.SubmitAsync("/devices", "unpair", ("Device", deviceId.ToString()));

        Assert.All([pairRefused, unpairRefused], page => Assert.Contains("within the last 10 minutes", page.Text, StringComparison.Ordinal));
        Assert.DoesNotContain(QrMarker, pairRefused.Html, StringComparison.Ordinal);
        Assert.Equal("devices", back.Location?.TrimStart('/'));
        Assert.Contains(QrMarker, paired.Html, StringComparison.Ordinal);
        Assert.Contains("class=\"fingerprint-words\"", paired.Html, StringComparison.Ordinal);
        MarkupAssert.NothingInline(paired.Html);
        Assert.DoesNotContain(QrMarker, (await browser.OpenAsync("/devices")).Html, StringComparison.Ordinal);
        Assert.Equal("devices?done=unpaired", unpaired.Location?.TrimStart('/'));
        Assert.NotNull(await UnpairedAtAsync(host, userId, deviceId));
    }

    [PostgresFact]
    public async Task TheStepUp_EndsAfterTenMinutes()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (passphrase, _) = await AccountSetupFlows.SetUpAsync(host, userId);
        await browser.UnlockThroughPageAsync(passphrase);

        host.Clock.Advance(TimeSpan.FromMinutes(11));
        var late = await browser.SubmitAsync("/devices", "pair");
        using var json = await browser.PostAsync("/account/devices/pairing");

        Assert.DoesNotContain(QrMarker, late.Html, StringComparison.Ordinal);
        Assert.Contains("within the last 10 minutes", late.Text, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, json.StatusCode);
    }

    [PostgresFact]
    public async Task TheQrCode_HoldsTheSameJsonAsThePairingRoute()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (passphrase, _) = await AccountSetupFlows.SetUpAsync(host, userId);
        await browser.UnlockThroughPageAsync(passphrase);
        using var response = await browser.PostAsync("/account/devices/pairing");
        var route = await response.Content.ReadAsStringAsync();

        var offer = JsonSerializer.Deserialize<VitalStream.Web.Devices.PairingOffer>(route, JsonSerializerOptions.Web)!;

        Assert.Equal(route, PairingQrCode.Payload(offer));
        var qr = PairingQrCode.For(offer);
        Assert.InRange(qr.Size, 29, 185);
        Assert.StartsWith("M", qr.Path, StringComparison.Ordinal);
        Assert.Equal(nameof(PairingQrCode), qr.ToString());
    }

    private static async Task<Guid> SeedDeviceAsync(IdentityHost host, Guid userId)
    {
        var now = host.Clock.GetUtcNow();
        var device = new Device
        {
            Id = Guid.NewGuid(), UserId = userId, Model = "Synthetic Phone", OsVersion = "1.0", PublicKey = new byte[32], TokenHash = new byte[32],
            CreatedAt = now, ExpiresAt = now.AddDays(30),
        };
        await using var context = host.Contexts.For(userId);
        context.Devices.Add(device);
        await context.SaveChangesAsync();
        return device.Id;
    }

    private static async Task<DateTimeOffset?> UnpairedAtAsync(IdentityHost host, Guid userId, Guid deviceId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Devices.Where(d => d.Id == deviceId).Select(d => d.RevokedAt).SingleAsync();
    }
}
