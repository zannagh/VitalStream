// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Accounts.KeyRotationTests;

namespace VitalStream.Web.Tests.Accounts;

[Trait("Db", "Postgres")]
public sealed class ResetTests
{
    [PostgresFact]
    public async Task Reset_NeedsAFreshSignInAndTheWord_NoPassphrase_AndAnySessionCanCancelIt()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, _) = await SetUpAccountAsync(host);
        using var other = await IdentityFlows.SignedInAsync(host, userId);

        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/account/reset", new { confirm = "Erase" })).StatusCode);
        var due = await RequestAsync(browser);
        Assert.Equal(host.Clock.GetUtcNow() + AccountReset.Delay, due);
        Assert.Equal(due, await RequestAsync(other));
        Assert.Equal(HttpStatusCode.NoContent, (await other.DeleteAsync("/account/reset")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync("/account/reset")).StatusCode);
        var view = await (await browser.GetAsync("/account/reset")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, view.GetProperty("dueAt").ValueKind);
        Assert.Equal(["ResetCancelled", "ResetRequested"], (await NoticeKindsAsync(browser)).Order());

        host.Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/reset", new { confirm = "erase" })).StatusCode);
        var bareId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var bare = await IdentityFlows.SignedInAsync(host, bareId);
        Assert.Equal(HttpStatusCode.Conflict, (await bare.PostAsync("/account/reset", new { confirm = "erase" })).StatusCode);
    }

    [PostgresFact]
    public async Task DueReset_WipesDataAndKeys_KeepsTheSignIn_AndSetupStartsTheNextKeyEpoch()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, _) = await SetUpAccountAsync(host);
        var (otherId, _, _, _) = await SetUpAccountAsync(host);
        var sample = Guid.NewGuid();
        await SyntheticData.AddAsync(host.Contexts, userId, sample);
        await SyntheticData.AddAsync(host.Contexts, otherId, Guid.NewGuid());
        await UnlockTests.UnlockAsync(browser, passphrase);
        var before = await UserAsync(host, userId);
        await RequestAsync(browser);

        host.Clock.Advance(AccountReset.Delay - TimeSpan.FromSeconds(1));
        await RunWorkerAsync(host);
        Assert.NotNull((await UserAsync(host, userId)).IdentityPublicKey);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await RunWorkerAsync(host);
        await RunWorkerAsync(host);

        var wiped = await UserAsync(host, userId);
        Assert.Null(wiped.IdentityPublicKey);
        Assert.Null(wiped.Manifest);
        Assert.Null(wiped.ResetDueAt);
        Assert.Equal(0, await RowCountAsync(host, userId));
        Assert.Equal(9, await RowCountAsync(host, otherId));
        await using (var context = host.Contexts.For(userId))
        {
            Assert.Equal(1, await context.Devices.CountAsync());
        }

        Assert.False(host.Factory.Services.GetRequiredService<KeyVault>().Sessions().Any());

        // The account and its sign-in stay (the old sessions simply ran out during the 72 hours).
        using var fresh = await IdentityFlows.SignedInAsync(host, userId);
        Assert.Equal(HttpStatusCode.OK, (await fresh.GetAsync("/auth/me")).StatusCode);
        Assert.Single((await NoticeKindsAsync(fresh)).Where(k => k == "ResetDone"));
        await AccountSetupFlows.SetUpAsync(fresh);
        var renewed = await UserAsync(host, userId);
        Assert.Equal(2, renewed.KeyEpoch);
        Assert.True(renewed.ManifestCounter > before.ManifestCounter);
        Assert.Throws<CryptographicException>(() => ManifestVerifier.Verify(renewed.Manifest!, Pin(before, host), host.Clock.GetUtcNow()));
        await SyntheticData.AddAsync(host.Contexts, userId, sample);
    }

    [PostgresFact]
    public async Task CancelledReset_IsNotCarriedOut()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, _) = await SetUpAccountAsync(host);
        await RequestAsync(browser);
        await browser.DeleteAsync("/account/reset");

        host.Clock.Advance(AccountReset.Delay);
        await RunWorkerAsync(host);

        Assert.NotNull((await UserAsync(host, userId)).IdentityPublicKey);
        using var later = await IdentityFlows.SignedInAsync(host, userId);
        Assert.Equal(HttpStatusCode.NoContent, (await UnlockTests.UnlockAsync(later, passphrase)).StatusCode);
    }

    private static async Task<DateTimeOffset> RequestAsync(Browser browser)
    {
        using var answer = await browser.PostAsync("/account/reset", new { confirm = "erase" });
        Assert.Equal(HttpStatusCode.Accepted, answer.StatusCode);
        return (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("dueAt").GetDateTimeOffset();
    }

    private static Task RunWorkerAsync(IdentityHost host) =>
        host.Factory.Services.GetServices<IHostedService>().OfType<ResetWorker>().Single().RunOnceAsync(CancellationToken.None);

    private static ManifestPin Pin(Core.Entities.User before, IdentityHost host) => ManifestVerifier.VerifyFirstUse(
        before.Manifest!,
        before.Id,
        SigningKeys.Fingerprint(SigningKeys.IdentityRole, before.IdentityPublicKey!),
        SigningKeys.Fingerprint(SigningKeys.QueueSigningRole, ManifestSigner.Decode(before.Manifest!).QueueSigningPublicKey),
        host.Clock.GetUtcNow()).Pin;

    private static async Task<Core.Entities.User> UserAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Users.AsNoTracking().SingleAsync();
    }

    // Rows a reset clears: samples, data keys, batches, queued writes, pending deletes, credentials, pairing codes, wraps
    // and group keys (each as many as there are, counted as one table each when present).
    private static async Task<int> RowCountAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        int[] counts =
        [
            await context.Samples.CountAsync(), await context.DataKeys.CountAsync(), await context.UploadBatches.CountAsync(),
            await context.WriteQueue.CountAsync(), await context.PendingDeletes.CountAsync(), await context.ApiCredentials.CountAsync(),
            await context.OneTimeTokens.CountAsync(t => t.Purpose == Core.Entities.TokenPurpose.Pairing),
            Math.Min(1, await context.KeyWraps.CountAsync()), Math.Min(1, await context.GroupKeys.CountAsync()),
        ];
        return counts.Sum();
    }
}
