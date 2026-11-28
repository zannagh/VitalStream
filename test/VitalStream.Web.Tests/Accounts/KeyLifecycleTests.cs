// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.UnlockTests;

namespace VitalStream.Web.Tests.Accounts;

[Trait("Db", "Postgres")]
public sealed class KeyLifecycleTests
{
    internal const string NewPassphrase = "plum Orbit-77 kettle ##swerve quietly";

    [PostgresFact]
    public async Task KeyChanges_NeedThePassphraseWithinTenMinutes()
    {
        await using var host = IdentityHost.Start();
        var (_, browser) = await AccountWithKeysAsync(host);
        using var anonymous = host.NewBrowser();

        Assert.Equal(HttpStatusCode.Unauthorized, (await ChangeAsync(anonymous, NewPassphrase)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ChangeAsync(browser, NewPassphrase)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/groups/vitals/rotate")).StatusCode);
        await UnlockAsync(browser, Passphrase);
        host.Clock.Advance(KeyVault.StepUpWindow);
        Assert.Equal(HttpStatusCode.Forbidden, (await ChangeAsync(browser, NewPassphrase)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/groups/vitals/rotate")).StatusCode);
        await UnlockAsync(browser, Passphrase);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsync("/account/groups/unknown/rotate")).StatusCode);
    }

    [PostgresFact]
    public async Task PassphraseChange_ReplacesOnlyThePassphraseWrap_AndLocksOtherSessions()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser) = await AccountWithKeysAsync(host);
        var recoveryId = await AddRecoveryWrapAsync(host, userId);
        using var other = await IdentityFlows.SignedInAsync(host, userId);
        await UnlockAsync(other, Passphrase);
        await UnlockAsync(browser, Passphrase);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ChangeAsync(browser, "password123")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ChangeAsync(browser, NewPassphrase)).StatusCode);

        await using var context = host.Contexts.For(userId);
        var wraps = await context.KeyWraps.AsNoTracking().ToListAsync();
        Assert.Equal(2, wraps.Count);
        Assert.Contains(wraps, w => w.Id == recoveryId);
        Assert.Single(wraps, w => w.Kind == KeyWrapKind.Passphrase);
        Assert.False(host.Factory.Services.GetRequiredService<KeyVault>().IsUnlocked(await OtherSessionAsync(host, userId, other), userId));
        Assert.Equal(HttpStatusCode.Forbidden, (await UnlockAsync(other, Passphrase)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await UnlockAsync(other, NewPassphrase)).StatusCode);
        Assert.Contains("PassphraseChanged", await NoticeKindsAsync(browser));
    }

    [PostgresFact]
    public async Task PassphraseChange_AcceptsTheOfferedPhraseOnlyWithItsToken()
    {
        await using var host = IdentityHost.Start();
        var (_, browser) = await AccountWithKeysAsync(host);
        await UnlockAsync(browser, Passphrase);
        var offer = await (await browser.GetAsync("/account/passphrase/offer")).Content.ReadFromJsonAsync<JsonElement>();
        var phrase = offer.GetProperty("offeredPassphrase").GetString()!;

        var answer = await browser.PostAsync("/account/passphrase", new { passphrase = phrase, offerToken = offer.GetProperty("offerToken").GetString() });

        Assert.Equal(HttpStatusCode.NoContent, answer.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await UnlockAsync(browser, phrase)).StatusCode);
    }

    [PostgresFact]
    public async Task GroupRotation_AddsAnEpoch_KeepsTheOldKey_AndPublishesAManifestPhonesAccept()
    {
        await using var host = IdentityHost.Start();
        using var instance = InstanceKeys.Load(TestKeyFile.Path);
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        await SyntheticKeys.SeedAsync(host.Contexts, userId, Passphrase, KdfParameters.Floor, instance.QueueSigningPublicKey);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        using var other = await IdentityFlows.SignedInAsync(host, userId);
        await UnlockAsync(other, Passphrase);
        await UnlockAsync(browser, Passphrase);
        var before = await ManifestAsync(host, userId);

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/groups/vitals/rotate")).StatusCode);

        var after = await ManifestAsync(host, userId);
        var pin = ManifestVerifier.VerifyFirstUse(before, userId, Fingerprint(before), SigningKeys.Fingerprint(SigningKeys.QueueSigningRole, instance.QueueSigningPublicKey), host.Clock.GetUtcNow()).Pin;
        var check = ManifestVerifier.Verify(after, pin, host.Clock.GetUtcNow());
        Assert.Equal(ManifestOutcome.Accepted, check.Outcome);
        Assert.Equal(2, check.Manifest.Groups.Single(g => g.Group == "vitals").GroupEpoch);
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        var session = vault.Sessions().Single();
        Assert.True(vault.TryUse(session, userId, k => k.AllGroupKeys.Keys.Where(g => g.Group == TypeGroup.Vitals).Count(), out var vitals));
        Assert.Equal(2, vitals);
        Assert.Contains("GroupRotated", await NoticeKindsAsync(browser));
        Assert.Equal(HttpStatusCode.NoContent, (await UnlockAsync(other, Passphrase)).StatusCode);
    }

    [PostgresFact]
    public async Task Unlock_PublishesTheNewQueueSigningKey_AfterTheOperatorReplacedIt()
    {
        await using var host = IdentityHost.Start();
        using var instance = InstanceKeys.Load(TestKeyFile.Path);
        using var oldQueueKey = SigningKeys.Create();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        await SyntheticKeys.SeedAsync(host.Contexts, userId, Passphrase, KdfParameters.Floor, SigningKeys.PublicKeyBytes(oldQueueKey));
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var before = await ManifestAsync(host, userId);

        await UnlockAsync(browser, Passphrase);
        await UnlockAsync(browser, Passphrase);

        var after = ManifestSigner.Decode(await ManifestAsync(host, userId));
        Assert.Equal(instance.QueueSigningPublicKey, after.QueueSigningPublicKey);
        Assert.True(after.Counter > ManifestSigner.Decode(before).Counter);
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "QueueSigningKeyChanged"));
    }

    [PostgresFact]
    public async Task Notices_OfAnotherAccount_CannotBeSeenOrMarked_AndMarkingNeedsAnUnlockedSession()
    {
        await using var host = IdentityHost.Start();
        var (aliceId, alice) = await AccountWithKeysAsync(host);
        var (_, bob) = await AccountWithKeysAsync(host);
        await UnlockAsync(alice, Passphrase);
        await ChangeAsync(alice, NewPassphrase);
        var notice = (await FeedAsync(alice)).GetProperty("notices")[0].GetProperty("id").GetGuid();

        Assert.Empty(await NoticeKindsAsync(bob));
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.PostAsync($"/account/notices/{notice}/read")).StatusCode);
        await UnlockAsync(bob, Passphrase);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync($"/account/notices/{notice}/read")).StatusCode);
        using var signedInOnly = await IdentityFlows.SignedInAsync(host, aliceId);
        Assert.Equal(HttpStatusCode.Forbidden, (await signedInOnly.PostAsync($"/account/notices/{notice}/read")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await alice.PostAsync($"/account/notices/{notice}/read")).StatusCode);
        var listed = await FeedAsync(alice);
        Assert.True(listed.GetProperty("notices")[0].GetProperty("read").GetBoolean());
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("resetDueAt").ValueKind);
        Assert.NotEqual(Guid.Empty, aliceId);
    }

    internal static Task<HttpResponseMessage> ChangeAsync(Browser browser, string passphrase) =>
        browser.PostAsync("/account/passphrase", new { passphrase });

    internal static async Task<List<string>> NoticeKindsAsync(Browser browser)
    {
        var notices = (await FeedAsync(browser)).GetProperty("notices");
        return [.. notices.EnumerateArray().Select(n => n.GetProperty("kind").GetString()!)];
    }

    internal static async Task<JsonElement> FeedAsync(Browser browser) =>
        await (await browser.GetAsync("/account/notices")).Content.ReadFromJsonAsync<JsonElement>();

    private static byte[] Fingerprint(byte[] signed) =>
        SigningKeys.Fingerprint(SigningKeys.IdentityRole, ManifestSigner.Decode(signed).IdentityPublicKey);

    private static async Task<byte[]> ManifestAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return (await context.Users.AsNoTracking().SingleAsync()).Manifest!;
    }

    private static async Task<Guid> OtherSessionAsync(IdentityHost host, Guid userId, Browser other)
    {
        await using var context = host.Contexts.For(userId);
        var hash = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(other.Session!));
        return await context.Sessions.Where(s => s.IdHash == hash).Select(s => s.Id).SingleAsync();
    }

    private static async Task<Guid> AddRecoveryWrapAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        var wrap = new KeyWrap { Id = Guid.NewGuid(), UserId = userId, Kind = KeyWrapKind.Recovery, KeyEpoch = 1, Kdf = KdfPolicy.RecoveryJson, Nonce = new byte[24], Ciphertext = new byte[48] };
        context.KeyWraps.Add(wrap);
        await context.SaveChangesAsync();
        return wrap.Id;
    }
}
