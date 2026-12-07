// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>Accounts whose phone holds the keys, made the only way phase 2 allows: in the database and the anchor directly.</summary>
internal static class PhoneAccounts
{
    /// <summary><c>GET /sync/v1/phone-manifest</c> with a challenge of 32 zero bytes, which every read must carry.</summary>
    public const string ManifestRead = "/sync/v1/phone-manifest?challenge=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    /// <summary>
    /// A paired phone on an account set to phone keys, after a reset the anchor recorded, so it holds no manifest and may
    /// take its first phone-signed one.
    /// </summary>
    public static async Task<(Guid UserId, SyntheticPhone Phone)> WithoutManifestAsync(IdentityHost host)
    {
        var (userId, _, phone) = await WithBrowserAsync(host);
        return (userId, phone);
    }

    /// <summary><see cref="WithoutManifestAsync"/>, with the signed-in browser that paired the phone.</summary>
    public static async Task<(Guid UserId, Browser Browser, SyntheticPhone Phone)> WithBrowserAsync(IdentityHost host)
    {
        var (userId, browser, phone) = await PairedAsync(host);
        await SetAuthorityAsync(host, userId, KeyAuthority.Phone);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        await anchors.StartCheck;
        var now = host.Clock.GetUtcNow();
        await ClearKeysAsync(host, userId);
        anchors.IntendResetRequest(userId, now);
        anchors.ConfirmResetRequest(userId, now);
        anchors.BeginReset(userId);
        anchors.FinishReset(userId, now);
        Assert.True(anchors.RecordPhoneOptIn(userId, now));
        return (userId, browser, phone);
    }

    public static async Task SetAuthorityAsync(IdentityHost host, Guid userId, KeyAuthority authority)
    {
        await using var context = host.Contexts.For(userId);
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.KeyAuthority, authority));
    }

    // What a carried-out reset leaves in the database: no identity key and no manifest.
    public static async Task ClearKeysAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        await context.Users.ExecuteUpdateAsync(u => u
            .SetProperty(x => x.IdentityPublicKey, (byte[]?)null)
            .SetProperty(x => x.Manifest, (byte[]?)null));
    }
}
