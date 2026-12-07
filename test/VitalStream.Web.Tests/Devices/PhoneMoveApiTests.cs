// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Manifest;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.PhoneAccounts;
using static VitalStream.Web.Tests.Devices.PhoneMoveFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The move from server keys to phone keys: started on the web, handed off to the one phone, switched by its change 2.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PhoneMoveApiTests
{
    [PostgresFact]
    public async Task Move_HandsTheKeysToThePhone_SwitchesOnItsChange2_ErasesTheOldKeys_AndTheServerManifestIsGone()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, phone) = await PairedWithPassphraseAsync(host);
        await host.Factory.Services.GetRequiredService<ManifestAnchors>().StartCheck;
        var (old, counter) = await ServerManifestAsync(host, userId);
        var (moveId, code) = await StartAsync(browser);
        using var oneTime = Key.Create(KeyAgreementAlgorithm.X25519);

        using var handed = await HandOffAsync(phone, moveId, code, oneTime);
        Assert.Equal(HttpStatusCode.OK, handed.StatusCode);
        var (seed, groups) = Open(await handed.Content.ReadFromJsonAsync<JsonElement>(), oneTime, userId, moveId, old, counter);
        Assert.NotEmpty(groups);
        Assert.Equal(HttpStatusCode.Forbidden, (await HandOffAsync(phone, moveId, code, oneTime)).StatusCode);

        var change2 = Change2(moveId, userId, old, seed, phone.DeviceId, host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 1000);
        using var done = await phone.SendAsync(HttpMethod.Post, Complete, body: change2);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Equal(counter + 1, (await done.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("counter").GetInt64());

        await using (var context = host.Contexts.For(userId))
        {
            var user = await context.Users.AsNoTracking().SingleAsync();
            Assert.Equal(KeyAuthority.Phone, user.KeyAuthority);
            Assert.Null(user.Manifest);
            Assert.Null(user.WrappedIdentityKey);
            Assert.Equal(old, user.SupersededManifest);
            Assert.All(await context.GroupKeys.ToListAsync(), g => Assert.Empty(g.WrappedPrivateKey));
            var listed = ManifestSigner.Decode(old).Groups.Select(g => g.Group).Order(StringComparer.Ordinal).ToList();
            Assert.Equal(listed, groups.Select(g => g.Group).Distinct().Order(StringComparer.Ordinal).ToList());
            Assert.Equal(listed.Count + 2, await context.PhoneKeySeals.CountAsync());
        }

        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        Assert.True(anchors.IsMoved(userId));
        Assert.Equal(HttpStatusCode.Gone, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync(ManifestRead)).StatusCode);
        Assert.NotEqual(HttpStatusCode.NoContent, (await UnlockTests.UnlockAsync(browser, passphrase)).StatusCode);

        // A database writer puts the server keys back: the anchor knows the move.
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u
                .SetProperty(x => x.KeyAuthority, KeyAuthority.Server)
                .SetProperty(x => x.Manifest, old));
        }

        Assert.Equal(HttpStatusCode.Gone, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);
        Assert.Null(anchors.Check(userId, old));
    }

    [PostgresFact]
    public async Task Start_NeedsAFreshPassphraseAndTheWords_AndTheHandoffOnlyTheOnePhoneAndTheRightCode()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, phone) = await PairedWithPassphraseAsync(host);
        await host.Factory.Services.GetRequiredService<ManifestAnchors>().StartCheck;
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync(Start, new { confirm = "move my keys" })).StatusCode);
        var (moveId, code) = await StartAsync(browser);
        using var oneTime = Key.Create(KeyAgreementAlgorithm.X25519);

        var second = await SyntheticPhone.PairAsync(host, browser);
        Assert.Equal(HttpStatusCode.Conflict, (await HandOffAsync(phone, moveId, code, oneTime)).StatusCode);
        using (var unpaired = await second.SendAsync(HttpMethod.Delete, "/sync/v1/device"))
        {
            Assert.True(unpaired.IsSuccessStatusCode);
        }

        var wrong = code.ToArray();
        wrong[0] ^= 1;
        Assert.Equal(HttpStatusCode.Forbidden, (await HandOffAsync(phone, moveId, wrong, oneTime)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await HandOffAsync(phone, Guid.NewGuid(), code, oneTime)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await HandOffAsync(phone, moveId, code, oneTime)).StatusCode);

        // A change 2 that does not follow the server manifest is refused, and the account stays as it was.
        var (old, _) = await ServerManifestAsync(host, userId);
        var nowMs = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var stranger = Change2(moveId, userId, old, SigningKeysSeed(), phone.DeviceId, nowMs);
        using var refused = await phone.SendAsync(HttpMethod.Post, Complete, body: stranger);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);

        // Cancelled before any change 2 was taken: the move is gone.
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync(Start)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(Start)).StatusCode);

        host.Clock.Advance(TimeSpan.FromMinutes(11));
        using var late = await browser.PostAsync(Start, new { confirm = "move my keys to my phone" });
        Assert.Equal(HttpStatusCode.Forbidden, late.StatusCode);
    }

    private static byte[] SigningKeysSeed() => RandomNumberGenerator.GetBytes(32);
}
