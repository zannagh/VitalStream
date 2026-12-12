// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.DeletionWorkerTests;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// The anchor decides when a deletion is carried out, and its tombstone keeps a deleted account deleted: rows put back
/// from a backup sign nobody in, by any path. A failed attempt that took grants away is reported when the deletion is
/// then cancelled.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class DeletionTombstoneTests
{
    // Tables a backup would bring back, in an order that satisfies their foreign keys.
    private static readonly string[] Restored =
        ["users", "group_keys", "devices", "api_credentials", "key_wraps", "data_keys", "samples", "passkeys", "sessions", "apple_accounts"];

    [PostgresFact]
    public async Task ColumnCleared_StillDeletesOnTime_AndColumnSetToNow_DoesNotHastenIt()
    {
        await using var host = IdentityHost.Start();
        var (cleared, clearedBrowser, _, _) = await AccountSetupFlows.SetUpAccountAsync(host);
        var (hastened, hastenedBrowser, _, _) = await AccountSetupFlows.SetUpAccountAsync(host);
        await DeletionRequestTests.RequestAsync(clearedBrowser);
        await DeletionRequestTests.RequestAsync(hastenedBrowser);
        await SetColumnAsync(host, cleared, null);
        await SetColumnAsync(host, hastened, host.Clock.GetUtcNow());

        host.Clock.Advance(TimeSpan.FromHours(1));
        await RunWorkerAsync(host);
        Assert.NotEqual(0, await RowsAsync(host, hastened));

        host.Clock.Advance(AccountDeletion.Delay);
        await RunWorkerAsync(host);
        Assert.Equal(0, await RowsAsync(host, cleared));
        Assert.Equal(0, await RowsAsync(host, hastened));
    }

    [PostgresFact]
    public async Task RowsRestoredAfterTheDeletion_SignNobodyIn()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await CredentialRotationTests.PairedAsync(host);
        using var authenticator = new SoftwareAuthenticator();
        await PasskeyFlows.AddPasskeyAsync(host, userId, authenticator, tagged: true);
        var (_, secret) = await CredentialFlows.CreatedAsync(browser);
        using var consumer = new SyntheticConsumer(host, secret);
        Assert.Equal(HttpStatusCode.OK, (await consumer.MeAsync()).StatusCode);
        await DeletionRequestTests.RequestAsync(browser);
        await BackUpAsync(host, userId);

        host.Clock.Advance(AccountDeletion.Delay);
        await RunWorkerAsync(host);
        Assert.Equal(0, await RowsAsync(host, userId));
        await RestoreAsync(host);
        Assert.NotEqual(0, await RowsAsync(host, userId));

        // A restored session is not live anyway after 7 days; one made afresh in the database is refused too.
        using var restoredSession = await IdentityFlows.SignedInAsync(host, userId);
        using var login = host.NewBrowser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await consumer.MeAsync()).StatusCode);
        Assert.NotEqual(HttpStatusCode.NoContent, (await PasskeyFlows.LoginAsync(login, authenticator)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await restoredSession.GetAsync("/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Get, "/sync/v1/manifest")).StatusCode);
    }

    [PostgresFact]
    public async Task FailedAttempt_ThenCancelled_TellsTheOwnerToPairAndMakeWriteCredentialsAgain()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, phone) = await CredentialRotationTests.PairedWithPassphraseAsync(host);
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
        using var owner = await IdentityFlows.SignedInAsync(host, userId);
        await AccountSetupFlows.UnlockAsync(host, userId, owner, passphrase);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync("/account/deletion")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Get, "/sync/v1/notices")).StatusCode);
        await using var context = host.Contexts.For(userId);
        Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.DeletionGrantsWithdrawn));
        Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.DeletionCancelled));
    }

    // As a database backup taken before the deletion: copies of the account's rows, outside the tables.
    internal static async Task BackUpAsync(IdentityHost host, Guid userId)
    {
        await using var admin = host.Database.CreateContextWithoutRetries(null);
        foreach (var table in Restored)
        {
            var column = table == "users" ? "id" : "user_id";
            var sql = string.Concat("CREATE TABLE backup_", table, " AS SELECT * FROM ", table, " WHERE ", column, " = @p0");
            await admin.Database.ExecuteSqlRawAsync(sql, new Npgsql.NpgsqlParameter("p0", userId));
        }
    }

    internal static async Task RestoreAsync(IdentityHost host)
    {
        await using var admin = host.Database.CreateContextWithoutRetries(null);
        foreach (var table in Restored)
        {
            await admin.Database.ExecuteSqlRawAsync(string.Concat("INSERT INTO ", table, " SELECT * FROM backup_", table));
        }
    }

    private static async Task SetColumnAsync(IdentityHost host, Guid userId, DateTimeOffset? value)
    {
        await using var context = host.Contexts.For(userId);
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.DeleteDueAt, value));
    }
}
