// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// Carrying out a due account deletion: every row of the account and its rights outside Postgres go, nothing of another
/// account, and only a request the anchor recorded long enough ago counts.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class DeletionWorkerTests
{
    [PostgresFact]
    public async Task DueOnlyInTheDatabase_DeletesNothing()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, _) = await PhoneSetupFlows.ReadyAsync(host);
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
        var (userId, browser, _, _) = await PhoneSetupFlows.ReadyAsync(host);
        await DeletionRequestTests.RequestAsync(browser);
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
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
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
        var (stuck, stuckBrowser, _, _) = await PhoneSetupFlows.ReadyAsync(host);
        var (next, nextBrowser, _, _) = await PhoneSetupFlows.ReadyAsync(host);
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
        var (userId, browser, _, _) = await PhoneSetupFlows.ReadyAsync(host);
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
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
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

    [PostgresFact]
    public async Task DueDeletion_RemovesEveryRowAndGrant_LeavesOtherAccounts_AndKeepsOnlyATombstone()
    {
        await using var host = IdentityHost.Start();
        var (moved, readerId, reader) = await CredentialGrantFlows.GrantedReaderAsync(host);
        var (other, otherReaderId, otherReader) = await CredentialGrantFlows.GrantedReaderAsync(host);
        var userId = moved.UserId;
        using var signer = SigningKeys.Create();
        var (writerId, _) = await CredentialFlows.CreatedAsync(moved.Browser, new
        {
            name = "Synthetic writer", readGroups = Array.Empty<string>(), writes = new[] { "vitals" }, readsOwnWrites = false,
            signingKey = Convert.ToBase64String(SigningKeys.PublicKeyBytes(signer)),
        });
        await SyntheticData.AddAsync(host.Contexts, userId, Guid.NewGuid());
        await SyntheticData.AddAsync(host.Contexts, other.UserId, Guid.NewGuid());
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        var head = await HeadAsync(host, userId);
        Assert.True(anchors.CheckPhone(userId, head));
        Assert.NotEmpty((await CredentialFlows.GrantedKeysAsync(host, userId, readerId)).Wraps);
        Assert.True(host.Factory.Services.GetRequiredService<WriteGrants>().Allows(writerId, userId));

        var otherRows = await RowsAsync(host, other.UserId);
        await DeletionRequestTests.RequestAsync(moved.Browser);

        host.Clock.Advance(AccountDeletion.Delay - TimeSpan.FromSeconds(1));
        await RunWorkerAsync(host);
        Assert.NotEqual(0, await RowsAsync(host, userId));
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await RunWorkerAsync(host);
        await RunWorkerAsync(host);

        Assert.Equal(0, await RowsAsync(host, userId));
        Assert.Equal(otherRows, await RowsAsync(host, other.UserId));
        Assert.False(host.Factory.Services.GetRequiredService<WriteGrants>().Allows(writerId, userId));
        Assert.Equal(CredentialAuthOutcome.Unknown, await CredentialFlows.AuthenticateAsync(host, reader));
        Assert.Equal(CredentialAuthOutcome.Accepted, await CredentialFlows.AuthenticateAsync(host, otherReader));
        Assert.NotEmpty((await CredentialFlows.GrantedKeysAsync(host, other.UserId, otherReaderId)).Wraps);

        // Signed out everywhere: the session, the phone; the other account's phone still works.
        Assert.Equal(HttpStatusCode.Unauthorized, (await moved.Browser.GetAsync("/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await moved.Phone.SendAsync(HttpMethod.Get, "/sync/v1/notices")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.Phone.SendAsync(HttpMethod.Get, "/sync/v1/notices")).StatusCode);

        // The anchor no longer names the account, yet never vouches for its old manifest again.
        Assert.True(anchors.IsDeleted(userId));
        Assert.False(anchors.CheckPhone(userId, head));
        Assert.Throws<InvalidOperationException>(() => anchors.ProposePhone(userId, head, head));
        Assert.DoesNotContain(userId.ToString(), await File.ReadAllTextAsync(host.AnchorFile), StringComparison.OrdinalIgnoreCase);
        Assert.False(anchors.HasDeleteRequest(userId));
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

    private static async Task<PhoneAnchor> HeadAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        var row = await context.PhoneManifests.AsNoTracking().OrderByDescending(r => r.Counter).FirstAsync();
        var pin = (await context.Users.AsNoTracking().SingleAsync()).PhonePin!;
        return new PhoneAnchor(row.Counter, row.Hash, SHA256.HashData(pin));
    }
}
