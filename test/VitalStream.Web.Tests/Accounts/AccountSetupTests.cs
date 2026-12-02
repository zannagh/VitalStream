// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Identity;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.AccountSetupFlows;

namespace VitalStream.Web.Tests.Accounts;

[Trait("Db", "Postgres")]
public sealed class AccountSetupTests
{
    private const string Strong = "vq8 Lantern-orbit 3 fizzled ##mauve";

    [PostgresFact]
    public async Task Setup_SavesKeysConsentAndManifestOne_OnlyAfterTheLastGroupIsConfirmed()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var view = await ViewAsync(browser);
        Assert.True(view.GetProperty("required").GetBoolean());
        Assert.Equal(ConsentText.Version, view.GetProperty("consentVersion").GetString());

        var (passphrase, _, code) = await StartWithOfferAsync(browser);
        Assert.Matches("^([0-9A-HJKMNP-TV-Z]{4}-){7}[0-9A-HJKMNP-TV-Z]{4}$", code);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(browser, "0000")).StatusCode);
        Assert.Null((await LoadUserAsync(host, userId)).IdentityPublicKey);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(browser, $" {LastGroup(code).ToLowerInvariant()} ")).StatusCode);

        var user = await LoadUserAsync(host, userId);
        Assert.Equal(ConsentText.Version, user.ConsentVersion);
        Assert.Equal(host.Clock.GetUtcNow().ToUnixTimeMilliseconds(), user.ConsentedAt!.Value.ToUnixTimeMilliseconds());
        Assert.Equal(1, user.KeyEpoch);
        Assert.Equal(host.Clock.GetUtcNow().ToUnixTimeMilliseconds(), user.ManifestCounter);
        Assert.False((await ViewAsync(browser)).GetProperty("required").GetBoolean());
        await AssertKeysOpenAsync(host, user, passphrase, code);
    }

    [PostgresFact]
    public async Task Setup_RefusesWeakPassphrasesMissingConsentAndASecondSetup()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var view = await ViewAsync(browser);
        var offered = view.GetProperty("offeredPassphrase").GetString()!;
        var token = view.GetProperty("offerToken").GetString()!;

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await browser.PostAsync("/account/setup", Body("password123"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await browser.PostAsync("/account/setup", Body("synthetic member", token))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/account/setup", Body(offered, token, consent: false))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/account/setup", Body(offered, token, version: "older"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsync("/account/setup", Body("vq8 Lantern-orbit 3 fizzled ##mauve"))).StatusCode);

        await SetUpAsync(browser);
        Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsync("/account/setup", Body(offered, token))).StatusCode);
        using var anonymous = host.NewBrowser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/account/setup", Body(offered, token))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/account/setup")).StatusCode);
    }

    [PostgresFact]
    public async Task Confirm_DropsTheSetupAfterFiveWrongAnswers_OrOnceItExpired()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (_, _, code) = await StartWithOfferAsync(browser);

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(browser, "0000")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Gone, (await ConfirmAsync(browser, "0000")).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await ConfirmAsync(browser, LastGroup(code))).StatusCode);

        var (_, _, second) = await StartWithOfferAsync(browser);
        host.Clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(HttpStatusCode.Gone, (await ConfirmAsync(browser, LastGroup(second))).StatusCode);
        Assert.Null((await LoadUserAsync(host, userId)).IdentityPublicKey);
    }

    [PostgresFact]
    public async Task Setup_OfAnotherAccount_CannotBeSeenOrConfirmed()
    {
        await using var host = IdentityHost.Start();
        var alice = await IdentityFlows.SeedAccountAsync(host.Contexts);
        var bob = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var aliceBrowser = await IdentityFlows.SignedInAsync(host, alice);
        using var bobBrowser = await IdentityFlows.SignedInAsync(host, bob);
        var (_, _, code) = await StartWithOfferAsync(aliceBrowser);

        Assert.Equal(HttpStatusCode.Gone, (await ConfirmAsync(bobBrowser, LastGroup(code))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(aliceBrowser, LastGroup(code))).StatusCode);
        Assert.Null((await LoadUserAsync(host, bob)).IdentityPublicKey);
        await using var context = host.Contexts.For(bob);
        Assert.Empty(await context.GroupKeys.ToListAsync());
        Assert.Empty(await context.KeyWraps.ToListAsync());
    }

    [PostgresFact]
    public async Task ConcurrentConfirms_SaveTheKeysOnce()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (_, _, code) = await StartWithOfferAsync(browser);

        var answers = await Task.WhenAll(ConfirmAsync(browser, LastGroup(code)), ConfirmAsync(browser, LastGroup(code)));

        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.NoContent);
        await using var context = host.Contexts.For(userId);
        Assert.Equal(2, await context.KeyWraps.CountAsync());
        Assert.Equal(Enum.GetValues<TypeGroup>().Length, await context.GroupKeys.CountAsync());
    }

    [PostgresFact]
    public async Task Setup_BelongsToTheSessionThatStartedIt_WhichMustBeFreshlySignedIn()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var holder = await IdentityFlows.SignedInAsync(host, userId);
        using var other = await IdentityFlows.SignedInAsync(host, userId);
        var (_, _, code) = await StartWithOfferAsync(holder);

        Assert.Equal(HttpStatusCode.Conflict, (await other.PostAsync("/account/setup", Body(Strong))).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await ConfirmAsync(other, LastGroup(code))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(holder, LastGroup(code))).StatusCode);

        var lateId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var late = await IdentityFlows.SignedInAsync(host, lateId);
        host.Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(HttpStatusCode.Forbidden, (await late.PostAsync("/account/setup", Body(Strong))).StatusCode);
    }

    [PostgresFact]
    public async Task Setup_DoesNotOutliveItsSession()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var loggedOut = await IdentityFlows.SignedInAsync(host, userId);
        var (_, _, firstCode) = await StartWithOfferAsync(loggedOut);
        await loggedOut.PostAsync("/auth/logout");
        using var second = await IdentityFlows.SignedInAsync(host, userId);
        var (_, _, secondCode) = await StartWithOfferAsync(second);

        // The second session ends without signing out (expired); a fresh sign-in gets its own setup, not 409.
        await using (var context = host.Contexts.For(userId))
        {
            await context.Sessions.ExecuteUpdateAsync(u => u.SetProperty(s => s.ExpiresAt, host.Clock.GetUtcNow()));
        }

        using var fresh = await IdentityFlows.SignedInAsync(host, userId);
        var (_, _, freshCode) = await StartWithOfferAsync(fresh);
        Assert.NotEqual(secondCode, freshCode);
        Assert.NotEqual(firstCode, freshCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(fresh, LastGroup(freshCode))).StatusCode);
    }

    [PostgresFact]
    public async Task SetupStarts_AreLimitedPerAccount()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.PostAsync("/account/setup", Body(Strong))).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.PostAsync("/account/setup", Body(Strong))).StatusCode);
    }

    private static async Task<User> LoadUserAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Users.AsNoTracking().SingleAsync();
    }

    // What unlock and recovery will rely on: both wraps open RK, RK opens IK and every group key, and manifest 1 verifies.
    private static async Task AssertKeysOpenAsync(IdentityHost host, User user, string passphrase, string code)
    {
        await using var context = host.Contexts.For(user.Id);
        var wraps = await context.KeyWraps.AsNoTracking().ToListAsync();
        var passphraseWrap = wraps.Single(w => w.Kind == KeyWrapKind.Passphrase);
        var recoveryWrap = wraps.Single(w => w.Kind == KeyWrapKind.Recovery);
        using var instance = InstanceKeys.Load(TestKeyFile.Path);
        Assert.Equal(instance.Pepper.Id, passphraseWrap.PepperId);
        Assert.Equal(KdfParameters.Floor, KdfPolicy.FromJson(passphraseWrap.Kdf));

        using var rootKey = RootKeyWraps.UnwrapWithPassphrase(
            new WrapHeader(user.Id, passphraseWrap.Id, 1), passphrase, KdfParameters.Floor, instance.Pepper, ToWrapped(passphraseWrap));
        using var recoveryCode = RecoveryCode.Parse(code);
        using var recovered = RootKeyWraps.UnwrapWithRecoveryCode(new WrapHeader(user.Id, recoveryWrap.Id, 1), recoveryCode, ToWrapped(recoveryWrap));
        using var identity = recovered.OpenPrivateKey(RootSealSlot.Identity(user.Id, 1), user.WrappedIdentityKey!);
        Assert.Equal(user.IdentityPublicKey, SigningKeys.PublicKeyBytes(identity));
        foreach (var group in await context.GroupKeys.AsNoTracking().ToListAsync())
        {
            using var key = rootKey.OpenPrivateKey(RootSealSlot.Group(user.Id, 1, TypeGroupNames.NameOf(group.Group), 1), group.WrappedPrivateKey);
            Assert.Equal(group.PublicKey, GroupKeys.PublicKeyBytes(key));
        }

        var check = ManifestVerifier.VerifyFirstUse(
            user.Manifest!,
            user.Id,
            SigningKeys.Fingerprint(SigningKeys.IdentityRole, user.IdentityPublicKey!),
            SigningKeys.Fingerprint(SigningKeys.QueueSigningRole, instance.QueueSigningPublicKey),
            host.Clock.GetUtcNow());
        Assert.Equal(user.ManifestCounter, check.Manifest.Counter);

        // Every group but the two context groups, which the manifest lists only once the owner turns them on.
        Assert.Equal(Enum.GetValues<TypeGroup>().Length - 2, check.Manifest.Groups.Count);
    }

    private static WrappedKey ToWrapped(KeyWrap wrap) => new(wrap.Salt, wrap.Nonce, wrap.Ciphertext);
}
