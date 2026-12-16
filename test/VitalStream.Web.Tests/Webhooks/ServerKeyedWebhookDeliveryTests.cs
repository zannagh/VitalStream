// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using static VitalStream.Web.Tests.Webhooks.WebhookDeliveryTests;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Deliveries on an account whose server holds the keys: a hook deleted as leaked rotates its groups on the server. They go with the server-keyed core.</summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedWebhookDeliveryTests
{
    [PostgresFact]
    public async Task AfterAGroupRotation_NewRecordsStillOpen()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        var (leaked, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(stage.Browser, leaked, "leaked")).StatusCode);
        await stage.UploadAsync(1, marker: "after rotation ");

        await stage.RunAsync();

        Assert.Equal(["after rotation 0"], Open(stage.Body(0)));
        Assert.Equal(2, Assert.Single(stage.Body(0).GetProperty("keys").GetProperty("groups").EnumerateArray()).GetProperty("groupEpoch").GetInt32());
    }
}
