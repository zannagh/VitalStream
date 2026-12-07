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
        AllowMove(host, userId);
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
        var receipt = await done.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(counter + 1, receipt.GetProperty("counter").GetInt64());

        // After a lost reply the phone asks for its head: the change 2 it sent.
        using var head = await phone.GetAsync(Head);
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        var named = await head.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(receipt.GetProperty("hash").GetString(), named.GetProperty("hash").GetString());
        Assert.Equal(counter + 1, named.GetProperty("counter").GetInt64());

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
        AllowMove(host, userId);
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

    [PostgresFact]
    public async Task PhoneOrApiKeyMadeAfterTheHandoff_StopsTheSwitch_AndEveryWrapGoesWithTheMove()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, phone) = await PairedWithPassphraseAsync(host);
        AllowMove(host, userId);
        await host.Factory.Services.GetRequiredService<ManifestAnchors>().StartCheck;
        var (old, counter) = await ServerManifestAsync(host, userId);
        var (moveId, code) = await StartAsync(browser);
        using var oneTime = Key.Create(KeyAgreementAlgorithm.X25519);
        using var handed = await HandOffAsync(phone, moveId, code, oneTime);
        var (seed, _) = Open(await handed.Content.ReadFromJsonAsync<JsonElement>(), oneTime, userId, moveId, old, counter);
        var change2 = Change2(moveId, userId, old, seed, phone.DeviceId, host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 1000);

        var second = await SyntheticPhone.PairAsync(host, browser);
        await AssertRefusedAsync(await phone.SendAsync(HttpMethod.Post, Complete, body: change2), "OtherDevices");
        using (var unpaired = await second.SendAsync(HttpMethod.Delete, "/sync/v1/device"))
        {
            Assert.True(unpaired.IsSuccessStatusCode);
        }

        var credentialId = await AddCredentialAsync(host, userId, expiresIn: TimeSpan.FromDays(1));
        await AssertRefusedAsync(await phone.SendAsync(HttpMethod.Post, Complete, body: change2), "HasClients");
        await using (var context = host.Contexts.For(userId))
        {
            await context.KeyWraps.Where(w => w.CredentialId == credentialId).ExecuteDeleteAsync();
            await context.ApiCredentials.Where(c => c.Id == credentialId).ExecuteDeleteAsync();
        }

        // An expired credential does not stop the move, but its wraps go with every other wrap.
        await AddCredentialAsync(host, userId, expiresIn: TimeSpan.FromDays(-1));
        await using (var context = host.Contexts.For(userId))
        {
            Assert.NotEqual(0, await context.KeyWraps.CountAsync());
        }

        using var done = await phone.SendAsync(HttpMethod.Post, Complete, body: change2);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        await using (var context = host.Contexts.For(userId))
        {
            Assert.Equal(0, await context.KeyWraps.CountAsync());
        }

        Assert.Empty(host.Factory.Services.GetRequiredService<KeyVault>().Sessions());
        var late = new { name = "late", scopes = new[] { "read:activity" } };
        using var issue = await browser.PostAsync("/account/credentials", late);
        Assert.False(issue.IsSuccessStatusCode);
    }

    [PostgresFact]
    public async Task RetryAfterALostCommitReply_LocksTheSessions_AndContextRowsOfAnUnlistedGroupStopTheStart()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, phone) = await PairedWithPassphraseAsync(host);
        AllowMove(host, userId);
        await host.Factory.Services.GetRequiredService<ManifestAnchors>().StartCheck;
        var (old, counter) = await ServerManifestAsync(host, userId);
        var (moveId, code) = await StartAsync(browser);
        using var oneTime = Key.Create(KeyAgreementAlgorithm.X25519);
        using var handed = await HandOffAsync(phone, moveId, code, oneTime);
        var (seed, _) = Open(await handed.Content.ReadFromJsonAsync<JsonElement>(), oneTime, userId, moveId, old, counter);
        var change2 = Change2(moveId, userId, old, seed, phone.DeviceId, host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 1000);
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        Assert.NotEmpty(vault.Sessions());

        // What a committed switch whose reply was lost leaves: the account holds phone keys; the retry finds it so.
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.KeyAuthority, KeyAuthority.Phone));
        }

        await AssertRefusedAsync(await phone.SendAsync(HttpMethod.Post, Complete, body: change2), "NotServerKeys");
        Assert.Empty(vault.Sessions());
        Assert.Equal(HttpStatusCode.Gone, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);

        // Location rows stored while context data is off: their keys would not be handed over, so no move starts.
        var (otherId, otherBrowser, _, otherPhone) = await PairedWithPassphraseAsync(host);
        AllowMove(host, otherId);
        await AddLocationRowAsync(host, otherId, otherPhone.DeviceId);
        var words = new { confirm = "move my keys to my phone" };
        await AssertRefusedAsync(await otherBrowser.PostAsync(Start, words), "ContextRows");
    }

    [PostgresFact]
    public async Task AnAccountNotOnTheAllowlist_IsRefusedAtEveryStep_AndToldSo()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, phone) = await PairedWithPassphraseAsync(host);
        await host.Factory.Services.GetRequiredService<ManifestAnchors>().StartCheck;
        Assert.False(await MoveAllowedAsync(await browser.GetAsync("/auth/me")));
        Assert.False(await MoveAllowedAsync(await phone.GetAsync("/sync/v1/manifest")));
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync(Head)).StatusCode);
        using (var refused = await browser.PostAsync(Start, new { confirm = "move my keys to my phone" }))
        {
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        }

        AllowMove(host, userId);
        Assert.True(await MoveAllowedAsync(await phone.GetAsync("/sync/v1/manifest")));
        var (old, counter) = await ServerManifestAsync(host, userId);
        var (moveId, code) = await StartAsync(browser);
        using var oneTime = Key.Create(KeyAgreementAlgorithm.X25519);
        DisallowMove(host, userId);
        Assert.Equal(HttpStatusCode.NotFound, (await HandOffAsync(phone, moveId, code, oneTime)).StatusCode);

        AllowMove(host, userId);
        using var handed = await HandOffAsync(phone, moveId, code, oneTime);
        var (seed, _) = Open(await handed.Content.ReadFromJsonAsync<JsonElement>(), oneTime, userId, moveId, old, counter);
        DisallowMove(host, userId);
        var samples = $"/sync/v1/phone-move/samples?moveId={moveId}";
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync(samples)).StatusCode);
        var change2 = Change2(moveId, userId, old, seed, phone.DeviceId, host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 1000);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.SendAsync(HttpMethod.Post, Complete, body: change2)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);
    }

    private static async Task<bool> MoveAllowedAsync(HttpResponseMessage answer)
    {
        using (answer)
        {
            return (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("phoneMoveAllowed").GetBoolean();
        }
    }

    private static async Task<Guid> AddCredentialAsync(IdentityHost host, Guid userId, TimeSpan expiresIn)
    {
        var now = host.Clock.GetUtcNow();
        var credential = new ApiCredential
        {
            Id = Guid.NewGuid(), UserId = userId, Name = "Synthetic", Verifier = RandomNumberGenerator.GetBytes(32),
            Scopes = ["read:activity"], KeyEpoch = 1, CreatedAt = now - TimeSpan.FromDays(2), ExpiresAt = now + expiresIn,
        };
        await using var context = host.Contexts.For(userId);
        context.ApiCredentials.Add(credential);
        context.KeyWraps.Add(new KeyWrap
        {
            Id = Guid.NewGuid(), UserId = userId, Kind = KeyWrapKind.Credential, Group = TypeGroup.Activity, GroupEpoch = 1,
            CredentialId = credential.Id, KeyEpoch = 1, Kdf = "{}", Nonce = RandomNumberGenerator.GetBytes(24),
            Ciphertext = RandomNumberGenerator.GetBytes(48),
        });
        await context.SaveChangesAsync();
        return credential.Id;
    }

    private static byte[] SigningKeysSeed() => RandomNumberGenerator.GetBytes(32);
}
