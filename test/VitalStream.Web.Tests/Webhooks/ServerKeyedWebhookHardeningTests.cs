// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Tests;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Webhook limits only an account whose server holds the keys reaches: a new secret is a rewrap by the server. They go with the server-keyed core.</summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedWebhookHardeningTests
{
    [PostgresFact]
    public async Task NewSecretsPerDay_AreLimited_AndOtherPortsRefused()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (id, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        for (var i = 0; i < WebhookPolicy.RotationsPerDay; i++)
        {
            await RotatedAsync(stage.Browser, id);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await PostAsync(stage, $"{id}/rotate"));
        Assert.True(await MayDeliverAsync(stage.Host, stage.UserId, id));
        var port = await stage.Browser.PostAsync("/account/webhooks", new { name = "port", url = "https://hooks.example.test:22/", publicKey = ReceiverKey.PublicText, groups = new[] { "activity" } });
        Assert.Equal(HttpStatusCode.BadRequest, port.StatusCode);
    }

    private static async Task<HttpStatusCode> PostAsync(WebhookStage stage, string path) =>
        (await stage.Browser.PostAsync("/account/webhooks/" + path, new { })).StatusCode;
}
