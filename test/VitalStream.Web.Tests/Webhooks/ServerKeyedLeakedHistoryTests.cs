// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>A webhook that once had more groups: its receiver still has their keys, whether or not the earlier key's rows are there.</summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedLeakedHistoryTests
{
    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHookThatOnceHadMoreGroups_DeletedAsLeaked_ChangesThemToo(bool hidden)
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        using var agent = new SyntheticConsumer(stage.Host, (await KeyAsync(stage.Browser, ["activity", "vitals"])).Key);
        var (hook, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity", "vitals");
        var earlier = (await WebhookFlows.RowsAsync(stage.Host, stage.UserId, hook)).Credential.Id;
        var fewer = await ReissueAsync(agent, ["activity"], change: true);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(agent, HttpMethod.Post, $"{ApiPath}/{hook}/rotate", fewer)).Status);
        if (hidden)
        {
            await using var context = stage.Host.Contexts.For(stage.UserId);
            await context.Notices.Where(n => n.CredentialId == earlier).ExecuteDeleteAsync();
            await context.KeyWraps.Where(w => w.CredentialId == earlier).ExecuteDeleteAsync();
            Assert.Equal(1, await context.ApiCredentials.Where(c => c.Id == earlier).ExecuteDeleteAsync());
        }

        Assert.Equal(HttpStatusCode.NoContent, (await WebhookFlows.DeleteAsync(stage.Browser, hook, "leaked")).StatusCode);

        await using var after = stage.Host.Contexts.For(stage.UserId);
        Assert.Equal(2, await after.GroupKeys.Where(g => g.Group == TypeGroup.Vitals).MaxAsync(g => g.GroupEpoch));
    }
}
