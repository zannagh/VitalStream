// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Writes;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// Account deletion as it behaves on a server-keyed account (the passphrase unlock decides who may cancel, and the
/// server-keyed phone and write fixtures hold the grants): they create server-keyed accounts and go with the server-keyed core.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedDeletionTests
{
    [PostgresFact]
    public async Task Request_NeedsTheWordAndARecentSignIn_OnlyAFreshPasskeyCancels()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, _) = await AccountSetupFlows.SetUpAccountAsync(host);
        using var other = await IdentityFlows.SignedInAsync(host, userId);
        using var apple = await IdentityFlows.SignedInAsync(host, userId, SignInMethod.Apple);

        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/account/deletion", new { confirm = "Delete" })).StatusCode);
        var requests = await Task.WhenAll(DeletionRequestTests.RequestAsync(browser), DeletionRequestTests.RequestAsync(other));
        var due = requests[0];

        Assert.Equal((host.Clock.GetUtcNow() + AccountDeletion.Delay).ToUnixTimeMilliseconds(), due.ToUnixTimeMilliseconds());
        Assert.Equal(due, requests[1]);
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "DeletionRequested"));
        Assert.Equal(due, (await FeedAsync(browser)).GetProperty("deletionDueAt").GetDateTimeOffset());
        Assert.True(host.Factory.Services.GetRequiredService<ManifestAnchors>().IsDeleteDue(userId, host.Clock.GetUtcNow() + AccountDeletion.Delay, AccountDeletion.Delay));

        Assert.Equal(HttpStatusCode.Forbidden, (await apple.DeleteAsync("/account/deletion")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await other.DeleteAsync("/account/deletion")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync("/account/deletion")).StatusCode);
        var view = await (await browser.GetAsync("/account/deletion")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, view.GetProperty("dueAt").ValueKind);
        Assert.Equal(["DeletionCancelled", "DeletionRequested"], (await NoticeKindsAsync(browser)).Order());
        Assert.False(host.Factory.Services.GetRequiredService<ManifestAnchors>().HasDeleteRequest(userId));

        // Later: the sign-in is old, and only a new one allows asking.
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/deletion", new { confirm = "delete" })).StatusCode);
        using var fresh = await IdentityFlows.SignedInAsync(host, userId);
        await DeletionRequestTests.RequestAsync(fresh);
    }

    [PostgresFact]
    public async Task IdentityKeyColumnCleared_DoesNotLetASignedInSessionCancel()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, _) = await AccountSetupFlows.SetUpAccountAsync(host);
        await DeletionRequestTests.RequestAsync(browser);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.IdentityPublicKey, (byte[]?)null));
        }

        using var fresh = await IdentityFlows.SignedInAsync(host, userId, SignInMethod.Apple);
        Assert.Equal(HttpStatusCode.Forbidden, (await fresh.DeleteAsync("/account/deletion")).StatusCode);
        Assert.Equal(JsonValueKind.String, (await FeedAsync(fresh)).GetProperty("deletionDueAt").ValueKind);
    }

    [PostgresFact]
    public async Task DueDeletion_RemovesEveryRowAndGrant_LeavesOtherAccounts_AndKeepsOnlyATombstone()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await WriteFlows.StartAsync(host);
        await using var bystander = await WriteFlows.StartAsync(host);
        var userId = flows.UserId;
        var (credentialId, _) = await flows.ConsumerAsync(["body"]);
        await bystander.ConsumerAsync(["body"]);
        await SyntheticData.AddAsync(host.Contexts, userId, Guid.NewGuid());
        await SyntheticData.AddAsync(host.Contexts, bystander.UserId, Guid.NewGuid());
        byte[] manifest;
        await using (var context = host.Contexts.For(userId))
        {
            manifest = (await context.Users.SingleAsync()).Manifest!;
        }

        var bystanderRows = await DeletionWorkerTests.RowsAsync(host, bystander.UserId);
        await DeletionRequestTests.RequestAsync(flows.Browser);

        host.Clock.Advance(AccountDeletion.Delay - TimeSpan.FromSeconds(1));
        await DeletionWorkerTests.RunWorkerAsync(host);
        Assert.NotEqual(0, await DeletionWorkerTests.RowsAsync(host, userId));
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await DeletionWorkerTests.RunWorkerAsync(host);
        await DeletionWorkerTests.RunWorkerAsync(host);

        Assert.Equal(0, await DeletionWorkerTests.RowsAsync(host, userId));
        Assert.Equal(bystanderRows, await DeletionWorkerTests.RowsAsync(host, bystander.UserId));
        var services = host.Factory.Services;
        Assert.False(services.GetRequiredService<DeviceGrants>().Names(flows.Phone.DeviceId, userId, GroupKeysPublic(flows)));
        Assert.False(services.GetRequiredService<WriteGrants>().Allows(credentialId, userId));
        Assert.True(services.GetRequiredService<DeviceGrants>().Names(bystander.Phone.DeviceId, bystander.UserId, GroupKeysPublic(bystander)));

        // Signed out everywhere: the session, the phone.
        Assert.Equal(HttpStatusCode.Unauthorized, (await flows.Browser.GetAsync("/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await flows.Phone.SendAsync(HttpMethod.Get, "/sync/v1/notices")).StatusCode);

        // The anchor no longer names the account, yet refuses its old manifest for good.
        var anchors = services.GetRequiredService<ManifestAnchors>();
        Assert.True(anchors.IsDeleted(userId));
        Assert.Null(anchors.Check(userId, manifest));
        Assert.Throws<InvalidOperationException>(() => anchors.Propose(userId, manifest));
        Assert.DoesNotContain(userId.ToString(), await File.ReadAllTextAsync(host.AnchorFile), StringComparison.OrdinalIgnoreCase);
        Assert.False(anchors.HasDeleteRequest(userId));
    }

    private static byte[] GroupKeysPublic(WriteFlows flows) => Crypto.Keys.GroupKeys.PublicKeyBytes(flows.DeviceKey);
}
