// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.AccountSetupFlows;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Accounts.KeyRotationTests;
using static VitalStream.Web.Tests.Credentials.CredentialFlows;

namespace VitalStream.Web.Tests.Credentials;

/// <summary>A full key replacement or recovery moves live credentials into the new key epoch; the secrets keep working.</summary>
[Trait("Db", "Postgres")]
public sealed class CredentialCarryOverTests
{
    [PostgresFact]
    public async Task FullRotation_CarriesTheCredential_WithTheSameSecretAndGroups()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, secret) = await CreatedAsync(browser, Body(read: ["sleep", "vitals"]));
        var before = await RowAsync(host, userId, id);

        await RotateAsync(browser);

        var after = await RowAsync(host, userId, id);
        Assert.Equal(before.KeyEpoch + 1, after.KeyEpoch);
        Assert.Equal(before.AccessWrapEpoch, after.AccessWrapEpoch);
        Assert.Equal(before.Verifier, after.Verifier);
        Assert.NotEqual(before.RowMac, after.RowMac);
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, secret));
        Assert.Equal(["sleep", "vitals"], await ReadableGroupsAsync(host, userId, id, secret));
        Assert.All(await WrapsAsync(host, userId, id), w => Assert.Equal(after.KeyEpoch, w.KeyEpoch));
        Assert.DoesNotContain("CredentialsStale", await NoticeKindsAsync(browser));
        Assert.False(ListedStale(await ListedAsync(browser), id));
    }

    [PostgresFact]
    public async Task ACarriedCredential_StillGetsTheNextGroupRotation_AndOldData()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, secret) = await CreatedAsync(browser, Body(read: ["vitals"]));
        var oldEpochs = (await WrapsAsync(host, userId, id)).Select(w => w.GroupEpoch).Order().ToList();

        await RotateAsync(browser);
        var carried = (await WrapsAsync(host, userId, id)).Select(w => w.GroupEpoch).Order().ToList();
        Assert.Equal(oldEpochs.Count + 1, carried.Count);
        Assert.Equal(oldEpochs.Append(oldEpochs.Max() + 1), carried);

        await UnlockTests.UnlockAsync(browser, NewPassphrase);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/groups/vitals/rotate")).StatusCode);

        Assert.Equal(carried.Count + 1, (await WrapsAsync(host, userId, id)).Count);
        Assert.Equal(["vitals"], await ReadableGroupsAsync(host, userId, id, secret));
    }

    [PostgresFact]
    public async Task Recovery_CarriesTheCredential_Too()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, code) = await SetUpAccountAsync(host);
        await UnlockTests.UnlockAsync(browser, passphrase);
        var (id, secret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        using var fresh = await IdentityFlows.SignedInAsync(host, userId);

        var newCode = await StartAsync(fresh, "/account/recover", new { recoveryCode = code, passphrase = NewPassphrase });
        Assert.Equal(HttpStatusCode.NoContent, (await fresh.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(newCode) })).StatusCode);

        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, secret));
        Assert.Equal(["sleep"], await ReadableGroupsAsync(host, userId, id, secret));
        Assert.DoesNotContain("CredentialsStale", await NoticeKindsAsync(fresh));
    }

    [PostgresFact]
    public async Task RevokedCredentials_AreNotCarried_AndStayWithoutKeys()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (revoked, revokedSecret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        var (live, liveSecret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, revoked)).StatusCode);

        await RotateAsync(browser);

        Assert.Empty(await WrapsAsync(host, userId, revoked));
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, revokedSecret));
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, liveSecret));
        Assert.NotEmpty(await WrapsAsync(host, userId, live));
        Assert.DoesNotContain("CredentialsStale", await NoticeKindsAsync(browser));
    }

    [PostgresFact]
    public async Task ACredentialWhoseKeyMaterialDoesNotOpen_IsLeftStale_AndTheRestAreCarried()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (broken, brokenSecret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        var (good, goodSecret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        await using (var context = host.Contexts.For(userId))
        {
            var wrap = context.KeyWraps.First(w => w.CredentialId == broken);
            wrap.Ciphertext[0] ^= 1;
            context.KeyWraps.Update(wrap);
            await context.SaveChangesAsync();
        }

        await RotateAsync(browser);

        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, brokenSecret));
        Assert.True(ListedStale(await ListedAsync(browser), broken));
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, goodSecret));
        Assert.Equal(["sleep"], await ReadableGroupsAsync(host, userId, good, goodSecret));
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "CredentialsStale"));
    }

    [PostgresFact]
    public async Task ACredentialMadeWhileTheRotationWaits_RefusesTheSave_AndIsCarriedByTheNextTry()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (first, _) = await CreatedAsync(browser, Body(read: ["sleep"]));
        var code = await StartAsync(browser, "/account/keys/rotate", new { passphrase = NewPassphrase });

        var (late, lateSecret) = await CreatedAsync(browser, Body(read: ["vitals"]));
        var confirmed = await browser.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(code) });

        Assert.NotEqual(HttpStatusCode.NoContent, confirmed.StatusCode);
        Assert.Equal(1, (await RowAsync(host, userId, late)).KeyEpoch);
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, lateSecret));

        await RotateAsync(browser);

        Assert.Equal(["vitals"], await ReadableGroupsAsync(host, userId, late, lateSecret));
        Assert.Equal(2, (await RowAsync(host, userId, first)).KeyEpoch);
    }

    private static async Task RotateAsync(Browser browser)
    {
        var code = await StartAsync(browser, "/account/keys/rotate", new { passphrase = NewPassphrase });
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(code) })).StatusCode);
    }

    private static bool ListedStale(JsonElement list, Guid id) =>
        list.EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == id).GetProperty("stale").GetBoolean();
}
