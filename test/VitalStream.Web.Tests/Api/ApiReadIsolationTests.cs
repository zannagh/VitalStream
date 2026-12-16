// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Api.ApiReadFlows;

namespace VitalStream.Web.Tests.Api;

/// <summary>
/// A credential reads its own account's samples of the groups its secret opens, and nothing else: not another
/// account's, not another group's, not by naming a sample id, and not by adding scope text in the database.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ApiReadIsolationTests
{
    [PostgresFact]
    public async Task AnotherAccountsSamples_AreNeverRead()
    {
        await using var host = IdentityHost.Start();
        var myAccount = await AccountAsync(host);
        var (mine, _, myPhone) = myAccount;
        var theirAccount = await AccountAsync(host);
        var (theirs, _, theirPhone) = theirAccount;
        using var phones = myPhone;
        using var other = theirPhone;
        var myUuids = await UploadAsync(host, mine, myPhone, 2);
        var theirUuids = await UploadAsync(host, theirs, theirPhone, 3);
        var (_, me) = await ConsumerAsync(host, myAccount, "activity");
        var (_, them) = await ConsumerAsync(host, theirAccount, "activity");
        using var consumers = me;
        using var others = them;

        Assert.Equal(myUuids, Uuids((await OkAsync(me, SamplesPath())).GetProperty("records")));
        Assert.Equal(myUuids.Order(), Uuids((await OkAsync(me, ChangesPath())).GetProperty("records")).Order());
        Assert.Equal(theirUuids, Uuids((await OkAsync(them, SamplesPath())).GetProperty("records")));
        foreach (var uuid in theirUuids)
        {
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(me, "/api/v1/samples/" + uuid));
        }

        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(them, "/api/v1/samples/" + myUuids[0]));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(me, "/api/v1/samples/" + myUuids[0]));

        var types = (await OkAsync(me, "/api/v1/types")).GetProperty("types");
        var span = Assert.Single(types.EnumerateArray());
        Assert.Equal(StepType, span.GetProperty("type").GetString());
        Assert.Equal(1_000_500, span.GetProperty("latestEndUs").GetInt64());
        var status = Assert.Single((await OkAsync(me, "/api/v1/sync-status")).GetProperty("groups").EnumerateArray());
        Assert.Equal(1_000_500, status.GetProperty("latestEndUs").GetInt64());
        Assert.Equal(2_000_500, Assert.Single((await OkAsync(them, "/api/v1/sync-status")).GetProperty("groups").EnumerateArray()).GetProperty("latestEndUs").GetInt64());
    }

    [PostgresFact]
    public async Task GroupsTheSecretDoesNotOpen_AreNeverRead()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        var (userId, _, phone) = account;
        using var owned = phone;
        var steps = await UploadAsync(host, userId, phone, 2);
        var hearts = await UploadAsync(host, userId, phone, 2, "vitals", HeartType);
        var (_, consumer) = await ConsumerAsync(host, account, "activity");
        var (_, both) = await ConsumerAsync(host, account, "activity", "vitals");
        using var c1 = consumer;
        using var c2 = both;

        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(consumer, SamplesPath(HeartType)));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(consumer, "/api/v1/samples/" + hearts[0]));
        Assert.Equal(steps.Order(), Uuids((await OkAsync(consumer, ChangesPath())).GetProperty("records")).Order());
        Assert.Equal([StepType], (await OkAsync(consumer, "/api/v1/types")).GetProperty("types").EnumerateArray().Select(t => t.GetProperty("type").GetString()));
        Assert.Equal(["activity"], (await OkAsync(consumer, "/api/v1/sync-status")).GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("group").GetString()));

        Assert.Equal(hearts, Uuids((await OkAsync(both, SamplesPath(HeartType))).GetProperty("records")));
        Assert.Equal(steps.Concat(hearts).Order(), Uuids((await OkAsync(both, ChangesPath())).GetProperty("records")).Order());
        Assert.Equal("vitals", (await OkAsync(both, "/api/v1/samples/" + hearts[1])).GetProperty("records")[0].GetProperty("group").GetString());
    }

    [PostgresFact]
    public async Task ScopeAddedInTheDatabase_RefusesTheCredential()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        var (userId, _, phone) = account;
        using var owned = phone;
        var hearts = await UploadAsync(host, userId, phone, 1, "vitals", HeartType);
        var (id, consumer) = await ConsumerAsync(host, account, "activity");
        using var c = consumer;
        await using (var context = host.Contexts.For(userId))
        {
            await context.ApiCredentials.Where(cr => cr.Id == id)
                .ExecuteUpdateAsync(u => u.SetProperty(cr => cr.Scopes, new[] { "read:activity", "read:vitals" }));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(consumer, SamplesPath(HeartType)));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(consumer, "/api/v1/samples/" + hearts[0]));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(consumer, ChangesPath()));
    }

    [PostgresFact]
    public async Task ScopedGroupThePhoneDidNotGrant_IsNotRead()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        var (userId, browser, phone) = account;
        using var owned = phone;
        var steps = await UploadAsync(host, userId, phone, 1);
        var hearts = await UploadAsync(host, userId, phone, 1, "vitals", HeartType);

        // Scoped for both groups, but the phone grants (and wraps its key for) activity only.
        var (id, credential) = await CredentialFlows.CreatedAsync(browser, CredentialFlows.Body(read: ["activity", "vitals"]));
        await account.GrantAsync(host, id, ["activity"]);
        using var consumer = new SyntheticConsumer(host, credential);

        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(consumer, SamplesPath(HeartType)));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(consumer, "/api/v1/samples/" + hearts[0]));
        Assert.Equal(steps, Uuids((await OkAsync(consumer, ChangesPath())).GetProperty("records")));
        Assert.Equal(["activity"], (await OkAsync(consumer, "/api/v1/sync-status")).GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("group").GetString()));
    }

    [PostgresFact]
    public async Task Cursor_WorksOnlyForTheCredentialAndQueryItWasIssuedTo()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        var (userId, _, phone) = account;
        var otherAccount = await AccountAsync(host);
        var (otherUser, _, otherPhone) = otherAccount;
        using var p1 = phone;
        using var p2 = otherPhone;
        await UploadAsync(host, userId, phone, 3);
        await UploadAsync(host, otherUser, otherPhone, 3);
        var (_, consumer) = await ConsumerAsync(host, account, "activity");
        var (_, sibling) = await ConsumerAsync(host, account, "activity");
        var (_, stranger) = await ConsumerAsync(host, otherAccount, "activity");
        using var c1 = consumer;
        using var c2 = sibling;
        using var c3 = stranger;
        var samples = (await OkAsync(consumer, SamplesPath(limit: 1))).GetProperty("nextCursor").GetString()!;
        var changes = (await OkAsync(consumer, ChangesPath(limit: 1))).GetProperty("nextCursor").GetString()!;
        var tampered = (samples[0] == 'A' ? "B" : "A") + samples[1..];

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(consumer, SamplesPath(limit: 1, cursor: samples)));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(consumer, ChangesPath(limit: 1, cursor: changes)));
        foreach (var path in new[]
        {
            SamplesPath(limit: 1, cursor: tampered),
            SamplesPath(limit: 1, cursor: changes),
            SamplesPath(limit: 1, cursor: samples, fromUs: 0),
            SamplesPath(limit: 1, cursor: samples, toUs: 5_000_000),
            ChangesPath(limit: 1, cursor: samples),
            ChangesPath(cursor: "not a cursor"),
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(consumer, path));
        }

        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(sibling, SamplesPath(limit: 1, cursor: samples)));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(sibling, ChangesPath(cursor: changes)));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(stranger, SamplesPath(limit: 1, cursor: samples)));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(stranger, ChangesPath(cursor: changes)));
    }
}
