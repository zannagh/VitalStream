// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Writes;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// Carrying out a due account deletion: every row of the account and its rights outside Postgres go, nothing of another
/// account, and only a request the anchor recorded long enough ago counts.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class DeletionWorkerTests
{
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

        var bystanderRows = await RowsAsync(host, bystander.UserId);
        await DeletionRequestTests.RequestAsync(flows.Browser);

        host.Clock.Advance(AccountDeletion.Delay - TimeSpan.FromSeconds(1));
        await RunWorkerAsync(host);
        Assert.NotEqual(0, await RowsAsync(host, userId));
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await RunWorkerAsync(host);
        await RunWorkerAsync(host);

        Assert.Equal(0, await RowsAsync(host, userId));
        Assert.Equal(bystanderRows, await RowsAsync(host, bystander.UserId));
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

    [PostgresFact]
    public async Task DueOnlyInTheDatabase_DeletesNothing()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, _) = await AccountSetupFlows.SetUpAccountAsync(host);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.DeleteDueAt, host.Clock.GetUtcNow() - TimeSpan.FromDays(30)));
        }

        await RunWorkerAsync(host);

        Assert.NotEqual(0, await RowsAsync(host, userId));
        Assert.False(host.Factory.Services.GetRequiredService<ManifestAnchors>().IsDeleted(userId));
    }

    [PostgresFact]
    public async Task CancelledDeletion_IsNotCarriedOut()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, _) = await AccountSetupFlows.SetUpAccountAsync(host);
        await DeletionRequestTests.RequestAsync(browser);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/account/deletion")).StatusCode);

        host.Clock.Advance(AccountDeletion.Delay);
        await RunWorkerAsync(host);

        using var later = await IdentityFlows.SignedInAsync(host, userId);
        Assert.Equal(HttpStatusCode.OK, (await later.GetAsync("/auth/me")).StatusCode);
        Assert.False(host.Factory.Services.GetRequiredService<ManifestAnchors>().IsDeleted(userId));
    }

    [PostgresFact]
    public async Task FailedCommit_KeepsTheAccountAndItsRequest_AndTheNextTickFinishesIt()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await CredentialRotationTests.PairedAsync(host);
        await DeletionRequestTests.RequestAsync(browser);
        await using (var admin = host.Database.CreateContextWithoutRetries(null))
        {
            await admin.Database.ExecuteSqlRawAsync(
                """
                CREATE FUNCTION refuse_user_delete() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'synthetic failure'; END $$;
                CREATE TRIGGER refuse_user_delete BEFORE DELETE ON users FOR EACH ROW EXECUTE FUNCTION refuse_user_delete();
                """);
        }

        host.Clock.Advance(AccountDeletion.Delay);
        await RunWorkerAsync(host);

        // Rights outside Postgres went first and stay gone (fail closed); the rows and the request stay.
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        Assert.NotEqual(0, await RowsAsync(host, userId));
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Get, "/sync/v1/notices")).StatusCode);
        Assert.True(anchors.HasDeleteRequest(userId));
        Assert.False(anchors.IsDeleted(userId));

        await using (var admin = host.Database.CreateContextWithoutRetries(null))
        {
            await admin.Database.ExecuteSqlRawAsync("DROP TRIGGER refuse_user_delete ON users;");
        }

        await RunWorkerAsync(host);
        Assert.Equal(0, await RowsAsync(host, userId));
        Assert.True(anchors.IsDeleted(userId));
    }

    [PostgresFact]
    public async Task OneAccountFailing_DoesNotHoldUpTheNext()
    {
        await using var host = IdentityHost.Start();
        var (stuck, stuckBrowser, _, _) = await AccountSetupFlows.SetUpAccountAsync(host);
        var (next, nextBrowser, _, _) = await AccountSetupFlows.SetUpAccountAsync(host);
        await DeletionRequestTests.RequestAsync(stuckBrowser);
        await DeletionRequestTests.RequestAsync(nextBrowser);
        await using (var admin = host.Database.CreateContextWithoutRetries(null))
        {
            // The id is a Guid the test made, not input.
            var sql = string.Concat(
                "CREATE FUNCTION refuse_one_delete() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'synthetic failure'; END $$; ",
                "CREATE TRIGGER refuse_one_delete BEFORE DELETE ON users FOR EACH ROW WHEN (OLD.id = '",
                stuck.ToString(),
                "') EXECUTE FUNCTION refuse_one_delete();");
            await admin.Database.ExecuteSqlRawAsync(sql);
        }

        host.Clock.Advance(AccountDeletion.Delay);
        await RunWorkerAsync(host);

        Assert.NotEqual(0, await RowsAsync(host, stuck));
        Assert.Equal(0, await RowsAsync(host, next));
    }

    [PostgresFact]
    public async Task LostCommitReply_IsFinishedFromTheDatabase_AtTheNextTick()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, _) = await AccountSetupFlows.SetUpAccountAsync(host);
        await DeletionRequestTests.RequestAsync(browser);
        host.Clock.Advance(AccountDeletion.Delay);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();

        // The attempt marks the anchor and commits, but nothing after the commit runs.
        anchors.BeginDelete(userId, host.Clock.GetUtcNow());
        await using (var context = host.Contexts.For(userId))
        {
            await context.Database.ExecuteSqlAsync($"DELETE FROM users WHERE id = {userId}");
        }

        Assert.False(anchors.IsDeleted(userId));
        await RunWorkerAsync(host);
        Assert.True(anchors.IsDeleted(userId));
    }

    [PostgresFact]
    public async Task HeldBackPhone_IsGoneWithTheAccount()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await CredentialRotationTests.PairedAsync(host);
        await DeletionRequestTests.RequestAsync(browser);
        Assert.Equal(HttpStatusCode.Conflict, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);
        var grants = host.Factory.Services.GetRequiredService<DeviceGrants>();
        Assert.True(grants.IsUnpairPending(phone.DeviceId, userId));

        host.Clock.Advance(AccountDeletion.Delay);
        await RunWorkerAsync(host);

        Assert.False(grants.IsUnpairPending(phone.DeviceId, userId));
        Assert.DoesNotContain(userId, grants.AccountsWithUnpairPending());
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/deletion")).StatusCode);
    }

    internal static Task RunWorkerAsync(IdentityHost host) =>
        host.Factory.Services.GetServices<IHostedService>().OfType<DeletionWorker>().Single().RunOnceAsync(CancellationToken.None);

    // Every row in any table of the model that belongs to the account (the account row itself included), so a table
    // added later and forgotten by the deletion makes this fail.
    internal static async Task<long> RowsAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Database.CreateContextWithoutRetries(null);
        long total = 0;
        foreach (var entity in context.Model.GetEntityTypes())
        {
            var table = entity.GetTableName()!;
            var column = table == "users" ? "id" : "user_id";

            // Table and column names come from the model, never from input.
            var sql = string.Concat("SELECT count(*) AS \"Value\" FROM ", table, " WHERE ", column, " = @p0");
            total += await context.Database.SqlQueryRaw<long>(sql, new Npgsql.NpgsqlParameter("p0", userId)).SingleAsync();
        }

        return total;
    }

    private static byte[] GroupKeysPublic(WriteFlows flows) => Crypto.Keys.GroupKeys.PublicKeyBytes(flows.DeviceKey);
}
