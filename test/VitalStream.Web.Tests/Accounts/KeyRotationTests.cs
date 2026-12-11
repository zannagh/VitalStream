// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.AccountSetupFlows;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;

namespace VitalStream.Web.Tests.Accounts;

[Trait("Db", "Postgres")]
public sealed class KeyRotationTests
{
    [PostgresFact]
    public async Task FullRotation_ReplacesEveryKey_KeepsOldGroupKeysReadable_AndAsksPhonesToConfirm()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, code) = await SetUpAccountAsync(host);
        using var other = await IdentityFlows.SignedInAsync(host, userId);
        await UnlockTests.UnlockAsync(browser, passphrase);
        var before = await UserAsync(host, userId);

        var newCode = await StartAsync(browser, "/account/keys/rotate", new { passphrase = NewPassphrase });
        Assert.Equal(1, (await UserAsync(host, userId)).KeyEpoch);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/account/keys/confirm", new { lastGroup = "0000" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(newCode) })).StatusCode);

        var after = await UserAsync(host, userId);
        Assert.Equal(2, after.KeyEpoch);
        Assert.NotEqual(before.IdentityPublicKey, after.IdentityPublicKey);
        Assert.Equal(ManifestOutcome.NeedsConfirmation, Check(before, after, host).Outcome);
        Assert.Equal(2 * Enum.GetValues<VitalStream.Core.Entities.TypeGroup>().Length, await GroupKeyCountAsync(host, userId));
        Assert.Equal(2 * Enum.GetValues<VitalStream.Core.Entities.TypeGroup>().Length, HeldGroupKeys(host, userId));
        Assert.Equal(HttpStatusCode.Forbidden, (await UnlockTests.UnlockAsync(other, passphrase)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await UnlockTests.UnlockAsync(other, NewPassphrase)).StatusCode);
        Assert.Contains("KeysRotated", await NoticeKindsAsync(browser));
        Assert.NotEqual(newCode, code);
    }

    [PostgresFact]
    public async Task Recovery_SetsANewPassphrase_IssuesANewCode_AndCrossSignsTheNewIdentityKey()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, code) = await SetUpAccountAsync(host);
        using var fresh = await IdentityFlows.SignedInAsync(host, userId);
        var before = await UserAsync(host, userId);

        var newCode = await StartAsync(fresh, "/account/recover", new { recoveryCode = code.ToLowerInvariant(), passphrase = NewPassphrase });
        Assert.Equal(HttpStatusCode.NoContent, (await fresh.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(newCode) })).StatusCode);

        var after = await UserAsync(host, userId);
        Assert.Equal(ManifestOutcome.IdentityRotated, Check(before, after, host).Outcome);
        Assert.Equal(2 * Enum.GetValues<VitalStream.Core.Entities.TypeGroup>().Length, HeldGroupKeys(host, userId));
        Assert.Contains("RecoveryUsed", await NoticeKindsAsync(fresh));
        using var later = await IdentityFlows.SignedInAsync(host, userId);
        Assert.Equal(HttpStatusCode.NoContent, (await UnlockTests.UnlockAsync(later, NewPassphrase)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await RecoverAsync(later, code, NewPassphrase)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RecoverAsync(later, newCode, NewPassphrase + " again")).StatusCode);
    }

    [PostgresFact]
    public async Task Recovery_IsRefusedWithoutAFreshSignIn_WithAWeakPassphrase_AndAfterFiveWrongCodes()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, code) = await SetUpAccountAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var wrong = string.Join('-', Enumerable.Repeat("0000", 8));

        Assert.Equal(HttpStatusCode.BadRequest, (await RecoverAsync(browser, "not a code", NewPassphrase)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await RecoverAsync(browser, wrong, "password123")).StatusCode);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await RecoverAsync(browser, wrong, NewPassphrase)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await RecoverAsync(browser, code, NewPassphrase)).StatusCode);
        Assert.Equal(5, (await NoticeKindsAsync(browser)).Count(k => k == "RecoveryFailed"));
        host.Clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(HttpStatusCode.Forbidden, (await RecoverAsync(browser, code, NewPassphrase)).StatusCode);
        using var anonymous = host.NewBrowser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await RecoverAsync(anonymous, code, NewPassphrase)).StatusCode);
    }

    [PostgresFact]
    public async Task Rotation_IsNotSaved_WhenTheKeysChangedMeanwhile_OrAnotherSessionHoldsOne()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, code) = await SetUpAccountAsync(host);
        using var other = await IdentityFlows.SignedInAsync(host, userId);
        await UnlockTests.UnlockAsync(browser, passphrase);
        var newCode = await StartAsync(browser, "/account/keys/rotate", new { passphrase = NewPassphrase });

        Assert.Equal(HttpStatusCode.Conflict, (await RecoverAsync(other, code, NewPassphrase)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/groups/sleep/rotate")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await browser.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(newCode) })).StatusCode);
        Assert.Equal(1, (await UserAsync(host, userId)).KeyEpoch);
        Assert.Equal(HttpStatusCode.NoContent, (await UnlockTests.UnlockAsync(other, passphrase)).StatusCode);
    }

    internal static async Task<(Guid UserId, Browser Browser, string Passphrase, string RecoveryCode)> SetUpAccountAsync(IdentityHost host)
    {
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (passphrase, code) = await SetUpAsync(host, userId);
        return (userId, browser, passphrase, code);
    }

    internal static async Task<string> StartAsync(Browser browser, string path, object body)
    {
        var started = await browser.PostForJsonAsync(path, body);
        return started.GetProperty("recoveryCode").GetString()!;
    }

    internal static Task<HttpResponseMessage> RecoverAsync(Browser browser, string code, string passphrase) =>
        browser.PostAsync("/account/recover", new { recoveryCode = code, passphrase });

    private static ManifestCheck Check(User before, User after, IdentityHost host)
    {
        var instance = ManifestSigner.Decode(before.Manifest!).QueueSigningPublicKey;
        var pin = ManifestVerifier.VerifyFirstUse(
            before.Manifest!,
            before.Id,
            SigningKeys.Fingerprint(SigningKeys.IdentityRole, before.IdentityPublicKey!),
            SigningKeys.Fingerprint(SigningKeys.QueueSigningRole, instance),
            host.Clock.GetUtcNow()).Pin;
        return ManifestVerifier.Verify(after.Manifest!, pin, host.Clock.GetUtcNow());
    }

    private static int HeldGroupKeys(IdentityHost host, Guid userId)
    {
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        var held = vault.Sessions().Select(s => vault.TryUse(s, userId, k => k.AllGroupKeys.Count, out var n) ? n : 0).Max();
        return held;
    }

    private static async Task<User> UserAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Users.AsNoTracking().SingleAsync();
    }

    private static async Task<int> GroupKeyCountAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.GroupKeys.CountAsync();
    }
}
