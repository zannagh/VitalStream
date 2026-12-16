// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>Accounts whose phone holds the keys, made by phone setup.</summary>
internal static class PhoneAccounts
{
    /// <summary><c>GET /sync/v1/phone-manifest</c> with a challenge of 32 zero bytes, which every read must carry.</summary>
    public const string ManifestRead = "/sync/v1/phone-manifest?challenge=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    /// <summary>
    /// A phone that finished setup on an account whose phone manifest is gone again after a reset the anchor recorded, so
    /// it holds no manifest and may take its first phone-signed one.
    /// </summary>
    public static async Task<(Guid UserId, SyntheticPhone Phone)> WithoutManifestAsync(IdentityHost host)
    {
        var (userId, _, phone) = await WithBrowserAsync(host);
        return (userId, phone);
    }

    /// <summary><see cref="WithoutManifestAsync"/>, with the signed-in browser that enrolled the phone.</summary>
    public static async Task<(Guid UserId, Browser Browser, SyntheticPhone Phone)> WithBrowserAsync(IdentityHost host)
    {
        var (userId, browser, phone, _) = await PhoneSetupFlows.ReadyAsync(host);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        var now = host.Clock.GetUtcNow();

        // What a carried-out reset leaves in the database: no phone manifest and no pin, while the anchor finished the reset.
        await using (var context = host.Contexts.For(userId))
        {
            await context.PhoneManifests.ExecuteDeleteAsync();
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.PhonePin, (byte[]?)null));
        }

        anchors.IntendResetRequest(userId, now);
        anchors.ConfirmResetRequest(userId, now);
        anchors.BeginReset(userId);
        anchors.FinishReset(userId, now);
        Assert.True(anchors.RecordPhoneOptIn(userId, now));
        return (userId, browser, phone);
    }
}
